from __future__ import annotations

import json
import threading
import time
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

from switchyard import ConnectionState, SwitchyardClient


class _Api:
    def __init__(self) -> None:
        self.calls = 0
        self.failures = 0
        self.value: Any = True
        self.version = 1
        self.received: dict[str, Any] | None = None
        self.emit_configuration = threading.Event()


def _serve(api: _Api) -> tuple[ThreadingHTTPServer, str]:
    class Handler(BaseHTTPRequestHandler):
        def do_POST(self) -> None:
            api.calls += 1
            body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
            api.received = json.loads(body)
            if api.failures > 0:
                api.failures -= 1
                self.send_response(503)
                self.end_headers()
                return
            payload = {
                "flagKey": api.received["flagKey"],
                "value": api.value,
                "variant": "enabled" if api.value is True else "variant",
                "reason": "TARGETING_MATCH",
                "version": api.version,
            }
            encoded = json.dumps(payload).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(encoded)))
            self.end_headers()
            self.wfile.write(encoded)

        def do_GET(self) -> None:
            if self.path != "/api/sdk/stream":
                self.send_response(404)
                self.end_headers()
                return
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.end_headers()
            self.wfile.write(b"event: ready\ndata: {}\n\n")
            self.wfile.flush()
            if api.emit_configuration.wait(2):
                self.wfile.write(b"event: configuration\ndata: {}\n\n")
                self.wfile.flush()

        def log_message(self, _format: str, *args: object) -> None:
            return

    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server, f"http://127.0.0.1:{server.server_port}"


class SwitchyardClientTests(unittest.TestCase):
    def setUp(self) -> None:
        self.api = _Api()
        self.server, self.url = _serve(self.api)
        self.clients: list[SwitchyardClient] = []

    def tearDown(self) -> None:
        for client in self.clients:
            client.close()
        self.api.emit_configuration.set()
        self.server.shutdown()
        self.server.server_close()

    def client(self, **options: Any) -> SwitchyardClient:
        client = SwitchyardClient(
            api_key="test-key",
            base_url=self.url,
            polling_interval=0,
            streaming=False,
            **options,
        )
        self.clients.append(client)
        return client

    def test_typed_evaluation_cache_and_context_contract(self) -> None:
        client = self.client(context={"plan": "pro"})
        self.assertTrue(client.get_boolean_value("new-checkout", False, {"targetingKey": "python-user"}))
        self.assertTrue(client.get_boolean_value("new-checkout", False, {"targetingKey": "python-user"}))
        self.assertEqual(self.api.calls, 1)
        self.assertEqual(
            self.api.received,
            {"flagKey": "new-checkout", "context": {"plan": "pro", "targetingKey": "python-user"}},
        )
        self.assertEqual(client.state, ConnectionState.CONNECTED)

    def test_bounded_retry_and_safe_fallback(self) -> None:
        self.api.failures = 3
        client = self.client(max_retries=2, retry_delay=0.001)
        details = client.get_details("new-checkout", False)
        self.assertEqual(self.api.calls, 3)
        self.assertFalse(details.value)
        self.assertEqual(details.source, "fallback")
        self.assertEqual(client.state, ConnectionState.OFFLINE)

    def test_stale_cache_is_used_after_an_outage(self) -> None:
        client = self.client(max_retries=0, cache_ttl=0.001)
        self.assertTrue(client.get_boolean_value("new-checkout", False))
        time.sleep(0.003)
        self.api.failures = 1
        details = client.get_details("new-checkout", False)
        self.assertTrue(details.value)
        self.assertEqual(details.source, "cache")
        self.assertEqual(client.state, ConnectionState.DEGRADED)

    def test_polling_refreshes_observed_flags(self) -> None:
        client = SwitchyardClient(
            api_key="test-key",
            base_url=self.url,
            cache_ttl=30,
            polling_interval=0.01,
            streaming=False,
        )
        self.clients.append(client)
        self.assertTrue(client.get_boolean_value("new-checkout", False))
        changed = threading.Event()
        client.on_change(changed.set)
        self.api.value = "ranked"
        self.api.version = 2
        with self.assertRaises(TypeError):
            client.get_json_value("new-checkout", "invalid")  # type: ignore[arg-type]
        self.api.value = False
        self.assertTrue(changed.wait(1))
        self.assertFalse(client.get_boolean_value("new-checkout", True))

    def test_sse_configuration_refreshes_and_notifies(self) -> None:
        client = SwitchyardClient(
            api_key="test-key",
            base_url=self.url,
            cache_ttl=30,
            polling_interval=0,
            stream_reconnect_delay=0.01,
        )
        self.clients.append(client)
        self.assertTrue(client.get_boolean_value("new-checkout", False))
        changed = threading.Event()
        client.on_change(changed.set)
        self.api.value = False
        self.api.version = 2
        self.api.emit_configuration.set()
        self.assertTrue(changed.wait(1))
        self.assertFalse(client.get_boolean_value("new-checkout", True))

    def test_all_supported_value_types_and_idempotent_close(self) -> None:
        client = self.client()
        self.api.value = "ranked"
        self.assertEqual(client.get_string_value("recommendations", "popular"), "ranked")
        self.api.value = 12.5
        self.assertEqual(client.get_number_value("discount", 0), 12.5)
        self.api.value = {"layout": "compact"}
        self.assertEqual(client.get_json_value("config", {}), {"layout": "compact"})
        client.close()
        client.close()
        self.assertEqual(client.state, ConnectionState.CLOSED)


if __name__ == "__main__":
    unittest.main()
