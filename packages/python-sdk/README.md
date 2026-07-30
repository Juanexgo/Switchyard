# switchyard-python

Server-side Python SDK for Switchyard. It has no runtime dependencies and
supports typed evaluation details, context-qualified caching, bounded retries,
safe fallback, polling and authenticated SSE refresh.

```python
from switchyard import SwitchyardClient

with SwitchyardClient(
    api_key=os.environ["SWITCHYARD_SDK_KEY"],
    base_url=os.environ["SWITCHYARD_URL"],
) as client:
    enabled = client.get_boolean_value(
        "new-checkout",
        False,
        {"targetingKey": "user-123", "country": "MX"},
    )
```

The environment key is a data-plane credential. Never embed it in a public
browser bundle and always rotate it after unintended disclosure.
