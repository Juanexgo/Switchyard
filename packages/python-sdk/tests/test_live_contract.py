from __future__ import annotations

import os
import unittest

from switchyard import SwitchyardClient


@unittest.skipUnless(
    os.environ.get("SWITCHYARD_SDK_KEY") and os.environ.get("SWITCHYARD_URL"),
    "Set SWITCHYARD_SDK_KEY and SWITCHYARD_URL to run the live contract.",
)
class LiveContractTests(unittest.TestCase):
    def test_boolean_contract_against_switchyard(self) -> None:
        with SwitchyardClient(
            api_key=os.environ["SWITCHYARD_SDK_KEY"],
            base_url=os.environ["SWITCHYARD_URL"],
            polling_interval=0,
            streaming=False,
        ) as client:
            details = client.get_details(
                "new-checkout",
                False,
                {"targetingKey": "python-live-contract", "country": "MX"},
            )
        self.assertIs(type(details.value), bool)
        self.assertEqual(details.source, "server")
        self.assertGreater(details.version, 0)
