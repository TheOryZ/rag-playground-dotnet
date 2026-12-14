# Shipment Tracking and Status Codes

**Document owner:** Operations · **Version:** 5.0

Every shipment has a 12-character tracking number starting with **KH**. Customers can track shipments in the portal or via the tracking API.

## Status codes
| Code | Meaning |
|---|---|
| CRE | Shipment created, label printed |
| PUP | Picked up from sender |
| HUB | Arrived at a sorting hub |
| TRN | In transit between hubs |
| OFD | Out for delivery |
| DLV | Delivered, proof of delivery captured |
| EXC | Exception, see exception handling guide |
| RTS | Returned to sender |

## Update frequency
Status updates are posted within **15 minutes** of a scan event. GPS position for full truckload shipments refreshes every **5 minutes**.

## Delivery windows
Standard parcel deliveries run Monday to Friday, 08:00 to 18:00. Saturday delivery is available as a paid option.
