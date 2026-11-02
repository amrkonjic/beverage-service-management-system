
# Architecture and domain decisions

## Confirmed decisions

### 1. Modular monolith
The backend starts as one ASP.NET Core Web API application.

### 2. Table session lifecycle
A table session is created when the first valid order is submitted.
It is manually closed by staff after payment has been confirmed.

### 3. Order delivery
Both the checkmark and X indicate successful physical delivery.
The X additionally flags the order for manager intervention.

### 4. Bar workflow
Bar preparation and communication are outside the first version.

## Open questions

- How should multiple guests scanning the same table QR code before the first order share access?
- Can a waiter take an order from a table assigned to another waiter?
- Are incoming orders visible to all waiters or only to waiters responsible for the relevant table?
- What exact action does the manager perform to resolve an order flagged with X?
- Should session closure be blocked while manager intervention is pending?
- How should duplicate guest order submissions be handled?

Record new decisions here with a date and a short explanation.
Do not silently change confirmed decisions.
