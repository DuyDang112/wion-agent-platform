# Synthetic connector API

The [declarative refund demo](../declarative-refund/README.md) calls
`GET /task/orders/{orderId}` with a disposable bearer credential. This local
service returns synthetic orders. The other routes serve connector and replay
regression tests.
