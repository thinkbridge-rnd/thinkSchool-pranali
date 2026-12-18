# Day 1 – Piece 5: Strategy-pattern refactor with Claude Code and Copilot

[![Day 1 Piece 5 tests](https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-piece5-tests.yml/badge.svg)](https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-piece5-tests.yml)

- **Repository:** https://github.com/pranaliwalekar29/thinkSchool-day1
- **This piece:** https://github.com/pranaliwalekar29/thinkSchool-day1/tree/main/Day1/piece5
- **CI runs:** https://github.com/pranaliwalekar29/thinkSchool-day1/actions/workflows/day1-piece5-tests.yml

## Objective

Take the messiest part of the Piece 4 refactor and improve it with AI tools, reviewing every change:

1. **Claude Code:** refactor it into strategy-pattern classes so new rules can be added without editing the service. Push back if it over-engineers.
2. **Copilot:** generate a test from the comment `// Test: validation rejects orders with negative quantity`, then two more tests along the same lines.
3. **Write-up:** `AI_REFLECTION.md`, 200–300 words.

## What changed

The part of Piece 4 chosen for this piece is the discount and shipping calculation in `OrderService`, where every rule was a hard-coded case in a `switch` expression on the discount code or shipping method.

| Before (Piece 4) | After (Piece 5) |
|---|---|
| Discount and shipping rules are cases in `switch` expressions inside `OrderService` | Each rule is a small class behind `IDiscountRule` or `IShippingRule` in `Services/Pricing/` |
| A new rule means editing `OrderService` | A new rule is a new class plus one line in `Program.cs` |
| — | `OrderService` takes the first rule that matches; if no shipping rule matches, the service applies the standard 5.99 charge itself |

Rule classes: `SaveTenDiscountRule`, `SaveTwentyDiscountRule`, `FreeShippingRule`, `ExpressShippingRule`, `OvernightShippingRule`.

The code started as an exact copy of Piece 4 (`Day1/piece4`), so the Piece 4 submission stays unchanged.

## Reviewing the AI output

**Claude Code:** its first plan made a `StandardShippingRule` a fallback that had to stay last in the registrations. If someone reordered them, an express order would silently be charged 5.99. I pushed back: the 5.99 default moved into `OrderService`, and tests were added for `FREESHIP` with overnight shipping and for an unknown shipping method (`"ground"` → 5.99).

**Copilot:** three mistakes I corrected:

1. It used a property that does not exist (`result.ErrorMessage` instead of `result.Error`).
2. Its "boundary" tests used 490 and 190, while its own comments said 499 and 199.99.
3. It shared one fake repository between two orders, so stock changes leaked from one order into the other.

I checked that the boundary tests really protect the thresholds by changing `500m` to `499m` and `>=` to `>` on purpose: the relevant tests failed.

## Tests

```powershell
dotnet test Day1/piece5/OrderRefactoring.Tests/OrderRefactoring.Tests.csproj
```

All 9 tests pass: the 4 tests from Piece 4 plus 5 new ones. The CI badge above shows the latest run.

| New test | What it checks |
|---|---|
| `CreateOrderAsync_RejectsNegativeQuantity` | An order with a negative quantity is rejected |
| `CreateOrderAsync_SaveTwenty_GivesNoDiscountJustBelow500` | SAVE20 gives no discount at a 499 subtotal |
| `CreateOrderAsync_SaveTwenty_GivesTwentyPercentAtExactly500` | SAVE20 gives 20% at exactly 500 |
| `CreateOrderAsync_ChargesShippingJustBelow200` | Shipping is charged at a 199.99 subtotal |
| `CreateOrderAsync_ShippingIsFreeAtExactly200` | Shipping is free at exactly 200 |

The existing totals test also covers `FREESHIP` with overnight shipping and an unknown shipping method.

## Known risk

Shipping rules are checked in registration order, so `FreeShippingRule` must stay first in `Program.cs`. The unit tests build their rules in the same order instead of reading it from `Program.cs`, so reordering `Program.cs` would not make them fail.

## Commits

| Commit | Message |
|---|---|
| Copy commit | Copy piece 4 code as the piece 5 starting point |
| Strategy refactor | Move discount and shipping rules into strategy classes |
| Copilot tests | Add boundary tests for quantity, SAVE20 and free shipping |
| Reflection | Add AI reflection on the strategy refactor |

These three Piece 5 commits were first made on 8–9 December on the `feature/pricing-strategy` branch, where they were reviewed. They were replayed into this folder with their original messages and dates. The test-reference fix that was a title-only commit on that branch is already on `main` as a separate commit with a full message, so it was not replayed here.

---

## AI_REFLECTION.md

Copied from `AI_REFLECTION.md` (272 words).

Claude Code was useful because it examined the promotion logic as a
whole and proposed a Strategy Pattern without changing the existing
business rules. Its plan preserved trimming, case-insensitive code
handling, the >= boundaries at 200 and 500, and the rule that shipping
is calculated using the pre-discount subtotal. It also avoided
unnecessary factories, reflection, and base classes.

However, its first plan made StandardShippingRule a fallback that had
to stay last. That ordering requirement was fragile: if the rules were
registered in a different order, an express order could silently receive
the standard $5.99 shipping charge. I pushed back and applied the two
changes: the service now handles the $5.99 fallback, and tests cover
FREESHIP with overnight shipping and an unknown shipping method. One
weakness remains: the test helper copies the order in Program.cs
instead of reading it, so reordering Program.cs would not make the
unit tests fail.

Copilot saved time by generating a test skeleton and using
CreateService, CreateRequest, and FakeOrderRepository correctly.
But it invented result.ErrorMessage instead of the actual Error
property. More importantly, it used 490 and 190 while its comments
described 499 and 199.99. Those incorrect boundaries were less obvious
than the compile error, and sharing one repository between two orders
also let stock changes leak between them.

At 2 AM, I would start with Claude Code when the issue spans unfamiliar
files, because understanding the wider flow matters first. Neither tool
proved the behaviour was correct. I did that by running dotnet test
and deliberately changing 500m to 499m and >= to >; the relevant
tests failed. That boundary check exposed a gap the original Copilot
tests missed.
