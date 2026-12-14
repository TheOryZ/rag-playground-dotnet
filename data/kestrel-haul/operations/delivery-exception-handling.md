# Delivery Exception Handling

When a shipment cannot be delivered, the driver sets status **EXC** with a reason code.

## Reason codes and actions
- **Recipient absent:** Leave a notice and retry the next working day. After **3 failed attempts** the parcel goes to the nearest pickup point for 7 days, then is returned to sender (RTS).
- **Wrong or incomplete address:** Customer support contacts the sender within **4 working hours** to correct it.
- **Damaged goods:** The driver photographs the damage, the recipient may refuse delivery, and a claim case is opened automatically.
- **Refused delivery:** Shipment returns to the hub and the sender is notified. Return costs are charged to the sender.
- **Access problems (closed site, no dock):** Dispatch calls the recipient to rearrange. Waiting time over 30 minutes is billable.

## Escalation
Exceptions on shipments flagged **Priority** are escalated to the duty manager within **30 minutes**.
