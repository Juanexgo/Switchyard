from __future__ import annotations

import json
import logging
import threading
import time
from dataclasses import dataclass
from enum import StrEnum
from typing import Any, Callable, Generic, Literal, Mapping, TypeVar, cast
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

T = TypeVar("T")
Context = Mapping[str, Any]
ChangeListener = Callable[[], None]
StateListener = Callable[["ConnectionState"], None]


class ConnectionState(StrEnum):
    CONNECTING = "connecting"
    CONNECTED = "connected"
    DEGRADED = "degraded"
    OFFLINE = "offline"
    CLOSED = "closed"


@dataclass(frozen=True, slots=True)
class EvaluationDetails(Generic[T]):
    flag_key: str
    value: T
    variant: str
    reason: str
    version: int
    source: Literal["server", "cache", "fallback"]


@dataclass(slots=True)
class _Cached:
    details: EvaluationDetails[Any]
    fetched_at: float


@dataclass(slots=True)
class _Observed:
    flag_key: str
    fallback: Any
    context: dict[str, Any]
    expected: str


class SwitchyardClient:
    """Thread-safe server-side client for Switchyard's data plane."""

    def __init__(
        self,
        *,
        api_key: str,
        base_url: str,
        timeout: float = 2.0,
        max_retries: int = 2,
        retry_delay: float = 0.1,
        polling_interval: float = 30.0,
        stream_reconnect_delay: float = 1.0,
        cache_ttl: float = 30.0,
        context: Context | None = None,
        streaming: bool = True,
        logger: logging.Logger | None = None,
    ) -> None:
        if not api_key.strip():
            raise ValueError("Switchyard api_key is required.")
        if not base_url.strip():
            raise ValueError("Switchyard base_url is required.")
        if timeout <= 0 or max_retries < 0 or retry_delay < 0:
            raise ValueError("Timeout and retry settings must be bounded positive values.")
        self._api_key = api_key
        self._base_url = base_url.rstrip("/")
        self._timeout = timeout
        self._max_retries = max_retries
        self._retry_delay = retry_delay
        self._polling_interval = max(0.0, polling_interval)
        self._stream_reconnect_delay = max(0.0, stream_reconnect_delay)
        self._cache_ttl = max(0.0, cache_ttl)
        self._default_context = dict(context or {})
        self._streaming = streaming
        self._logger = logger or logging.getLogger("switchyard")
        self._cache: dict[str, _Cached] = {}
        self._observed: dict[str, _Observed] = {}
        self._change_listeners: set[ChangeListener] = set()
        self._state_listeners: set[StateListener] = set()
        self._state = ConnectionState.CONNECTING
        self._lock = threading.RLock()
        self._closed = threading.Event()
        self._started = False
        self._threads: list[threading.Thread] = []
        self._stream_response: Any | None = None

    @property
    def state(self) -> ConnectionState:
        with self._lock:
            return self._state

    def initialize(self) -> None:
        with self._lock:
            if self._started or self._closed.is_set():
                return
            self._started = True
            if self._polling_interval > 0:
                self._start_thread("switchyard-poll", self._poll_loop)
            if self._streaming:
                self._start_thread("switchyard-stream", self._stream_loop)

    def set_context(self, context: Context) -> None:
        with self._lock:
            self._default_context = dict(context)

    def on_change(self, listener: ChangeListener) -> Callable[[], None]:
        with self._lock:
            self._change_listeners.add(listener)
        return lambda: self._discard_listener(self._change_listeners, listener)

    def on_state_change(self, listener: StateListener) -> Callable[[], None]:
        with self._lock:
            self._state_listeners.add(listener)
            state = self._state
        listener(state)
        return lambda: self._discard_listener(self._state_listeners, listener)

    def get_boolean_value(self, flag_key: str, fallback: bool, context: Context | None = None) -> bool:
        return self._evaluate(flag_key, fallback, context, "boolean").value

    def get_string_value(self, flag_key: str, fallback: str, context: Context | None = None) -> str:
        return self._evaluate(flag_key, fallback, context, "string").value

    def get_number_value(self, flag_key: str, fallback: float, context: Context | None = None) -> float:
        return self._evaluate(flag_key, fallback, context, "number").value

    def get_json_value(self, flag_key: str, fallback: T, context: Context | None = None) -> T:
        if not isinstance(fallback, (dict, list)):
            raise TypeError("JSON fallback must be a dict or list.")
        return self._evaluate(flag_key, fallback, context, "json").value

    def get_details(self, flag_key: str, fallback: T, context: Context | None = None) -> EvaluationDetails[T]:
        return self._evaluate(flag_key, fallback, context, _expected_type(fallback))

    def close(self) -> None:
        if self._closed.is_set():
            return
        self._closed.set()
        with self._lock:
            response = self._stream_response
        if response is not None:
            try:
                response.close()
            except Exception:
                pass
        for thread in tuple(self._threads):
            thread.join(timeout=min(max(self._timeout, 0.1), 2.0))
        self._set_state(ConnectionState.CLOSED)

    def __enter__(self) -> "SwitchyardClient":
        self.initialize()
        return self

    def __exit__(self, _type: object, _value: object, _traceback: object) -> None:
        self.close()

    def _evaluate(
        self,
        flag_key: str,
        fallback: T,
        context: Context | None,
        expected: str,
    ) -> EvaluationDetails[T]:
        if not flag_key.strip():
            raise ValueError("flag_key is required.")
        if self._closed.is_set():
            return self._fallback(flag_key, fallback)
        self.initialize()
        with self._lock:
            merged_context = {**self._default_context, **dict(context or {})}
        cache_key = _stable_key(flag_key, merged_context)
        with self._lock:
            self._observed[cache_key] = _Observed(flag_key, fallback, merged_context, expected)
            cached = self._cache.get(cache_key)
        if cached and time.monotonic() - cached.fetched_at < self._cache_ttl and _matches(cached.details.value, expected):
            return cast(EvaluationDetails[T], _with_source(cached.details, "cache"))
        try:
            return self._fetch_evaluation(flag_key, merged_context, expected, cache_key)
        except Exception as error:
            self._logger.warning("Switchyard evaluation failed for %s; using a safe local value: %s", flag_key, error)
            self._set_state(ConnectionState.DEGRADED if cached else ConnectionState.OFFLINE)
            if cached and _matches(cached.details.value, expected):
                return cast(EvaluationDetails[T], _with_source(cached.details, "cache"))
            return self._fallback(flag_key, fallback)

    def _fetch_evaluation(
        self,
        flag_key: str,
        context: dict[str, Any],
        expected: str,
        cache_key: str,
    ) -> EvaluationDetails[Any]:
        last_error: Exception | None = None
        for attempt in range(self._max_retries + 1):
            if self._closed.is_set():
                raise RuntimeError("Switchyard client is closed.")
            try:
                request = Request(
                    f"{self._base_url}/api/sdk/evaluate",
                    data=json.dumps({"flagKey": flag_key, "context": context}, separators=(",", ":")).encode(),
                    headers={"Content-Type": "application/json", "X-Switchyard-Key": self._api_key},
                    method="POST",
                )
                with urlopen(request, timeout=self._timeout) as response:
                    if response.status < 200 or response.status >= 300:
                        raise RuntimeError(f"Switchyard evaluation returned HTTP {response.status}.")
                    payload = json.load(response)
                value = payload.get("value")
                if not _matches(value, expected):
                    raise TypeError(f"Flag {flag_key} returned {_expected_type(value)}, expected {expected}.")
                details = EvaluationDetails(
                    flag_key=str(payload.get("flagKey", flag_key)),
                    value=value,
                    variant=str(payload.get("variant", "")),
                    reason=str(payload.get("reason", "UNKNOWN")),
                    version=int(payload.get("version", 0)),
                    source="server",
                )
                with self._lock:
                    previous = self._cache.get(cache_key)
                    self._cache[cache_key] = _Cached(details, time.monotonic())
                self._set_state(ConnectionState.CONNECTED)
                if previous and (previous.details.version != details.version or previous.details.value != details.value):
                    self._emit_change()
                return details
            except (HTTPError, URLError, TimeoutError, OSError, ValueError, TypeError, RuntimeError) as error:
                if isinstance(error, HTTPError):
                    error.close()
                last_error = error
                if attempt < self._max_retries:
                    self._closed.wait(self._retry_delay * (attempt + 1))
        raise last_error or RuntimeError("Switchyard evaluation failed.")

    def _refresh_observed(self) -> None:
        with self._lock:
            observed = tuple(self._observed.items())
        for cache_key, item in observed:
            try:
                self._fetch_evaluation(item.flag_key, item.context, item.expected, cache_key)
            except Exception as error:
                self._logger.debug("Switchyard background refresh failed for %s: %s", item.flag_key, error)
                self._set_state(ConnectionState.DEGRADED)

    def _poll_loop(self) -> None:
        while not self._closed.wait(self._polling_interval):
            self._refresh_observed()

    def _stream_loop(self) -> None:
        while not self._closed.is_set():
            try:
                request = Request(
                    f"{self._base_url}/api/sdk/stream",
                    headers={"Accept": "text/event-stream", "X-Switchyard-Key": self._api_key},
                )
                response = urlopen(request, timeout=max(self._timeout, 20.0))
                with self._lock:
                    self._stream_response = response
                event_name = ""
                for raw_line in response:
                    if self._closed.is_set():
                        break
                    line = raw_line.decode("utf-8").rstrip("\r\n")
                    if line.startswith("event:"):
                        event_name = line[6:].strip()
                    elif not line:
                        if event_name == "ready":
                            self._set_state(ConnectionState.CONNECTED)
                        elif event_name == "configuration":
                            self._refresh_observed()
                        event_name = ""
                if not self._closed.is_set():
                    raise RuntimeError("Switchyard stream ended.")
            except Exception as error:
                if not self._closed.is_set():
                    self._logger.debug("Switchyard stream disconnected; reconnecting: %s", error)
                    self._set_state(ConnectionState.DEGRADED)
                    self._closed.wait(self._stream_reconnect_delay)
            finally:
                with self._lock:
                    response = self._stream_response
                    self._stream_response = None
                if response is not None:
                    try:
                        response.close()
                    except Exception:
                        pass

    def _start_thread(self, name: str, target: Callable[[], None]) -> None:
        thread = threading.Thread(name=name, target=target, daemon=True)
        self._threads.append(thread)
        thread.start()

    def _set_state(self, state: ConnectionState) -> None:
        with self._lock:
            if self._state == state:
                return
            self._state = state
            listeners = tuple(self._state_listeners)
        for listener in listeners:
            self._notify(listener, state)

    def _emit_change(self) -> None:
        with self._lock:
            listeners = tuple(self._change_listeners)
        for listener in listeners:
            self._notify(listener)

    def _notify(self, listener: Callable[..., None], *arguments: object) -> None:
        try:
            listener(*arguments)
        except Exception as error:
            self._logger.exception("Switchyard listener failed: %s", error)

    def _discard_listener(self, collection: set[Any], listener: Any) -> None:
        with self._lock:
            collection.discard(listener)

    @staticmethod
    def _fallback(flag_key: str, fallback: T) -> EvaluationDetails[T]:
        return EvaluationDetails(flag_key, fallback, "fallback", "ERROR", 0, "fallback")


def _stable_key(flag_key: str, context: dict[str, Any]) -> str:
    return f"{flag_key}:{json.dumps(context, sort_keys=True, separators=(',', ':'), default=str)}"


def _expected_type(value: Any) -> str:
    if type(value) is bool:
        return "boolean"
    if type(value) is str:
        return "string"
    if isinstance(value, (int, float)) and not isinstance(value, bool):
        return "number"
    if isinstance(value, (dict, list)):
        return "json"
    raise TypeError("Fallback must be boolean, string, number, dict, or list.")


def _matches(value: Any, expected: str) -> bool:
    return (
        (expected == "boolean" and type(value) is bool)
        or (expected == "string" and type(value) is str)
        or (expected == "number" and isinstance(value, (int, float)) and not isinstance(value, bool))
        or (expected == "json" and isinstance(value, (dict, list)))
    )


def _with_source(details: EvaluationDetails[Any], source: Literal["cache"]) -> EvaluationDetails[Any]:
    return EvaluationDetails(details.flag_key, details.value, details.variant, details.reason, details.version, source)
