# Origin of the Payments action fixtures

All files are read from the test sources through `FixtureLoader` (`[CallerFilePath]`), so they are not copied to the
build output and the test project file does not change.

| File | Origin | Method |
| --- | --- | --- |
| `PaymentCheckoutRequest.full.json` | `payment-application`, commit `f0e69a46ef44b5a3d29fa2fe1ff68a94b51f45c7`, `Checkout.RegressionTests/Fixtures/Payment/PaymentCheckoutRequest.full.json` | byte-for-byte copy (`git show <SHA>:<path>`) |
| `PaymentCheckoutResult.full.json` | `payment-application`, commit `f0e69a46ef44b5a3d29fa2fe1ff68a94b51f45c7`, `Checkout.RegressionTests/Fixtures/Payment/PaymentCheckoutResult.full.json` | byte-for-byte copy (`git show <SHA>:<path>`) |
| `payment-block-v0.2.json` | reference JSON of the `0.2` payment block, in the published state format the engine runs (`inputActions`, `input`, `outputActions`, `outputs`), with `"notificationScope": "until_24h"` | created here |
| `payment-block-v0.2.in-block.json` | same as `payment-block-v0.2.json`, with `"notificationScope": "in_block"` in both settings | created here |
| `payment-settings-v0.2.without-notification-scope.json` | entry settings of the reference block without the `notificationScope` field | created here |
| `own-provider-v1-link.json`, `own-provider-v1-pix.json`, `own-provider-v1-bank-slip.json` | `order_details` the legacy (`0.1`) payment block script builds for an own provider link, Pix and bank slip, read from `portal-submodule-builder`, commit `970707e0ade9a77cd58cc1722f77a8e9fffd1655`, `templates/builder/payment/state/Actions.ts` (order details script), for the same synthetic block used by `PaymentsActionOwnProviderParityTests` | written by hand from the script; the only value not copied is the Pix `key_type` of a random key: the script sends `RANDOM_KEY`, which Meta does not accept, and the fixture holds `EVP` |

The contract fixtures change only after the same change lands in `payment-application`; re-copy them from the new
commit with the same method. All data is synthetic.
