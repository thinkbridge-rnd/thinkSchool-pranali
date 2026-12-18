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
