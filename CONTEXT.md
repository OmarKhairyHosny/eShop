# eShop Ordering

The part of eShop that accepts Orders from Buyers and tracks them through validation, payment, shipping and cancellation.

## Language

**Buyer**:
The Ordering-side record of a person who has placed at least one Order, tied to exactly one identity in the identity provider.
_Avoid_: Customer, user, account

**Caller**:
The authenticated identity on whose behalf a request is made.
_Avoid_: User, current user, client

**Order owner**:
The Buyer who placed an Order. Only the Order owner may view or cancel that Order; an Order with no Buyer has no owner.
_Avoid_: Order user, order customer

**Administrator**:
A Caller entitled to ship Orders. Being an Order owner never confers this.
_Avoid_: Admin user, staff
