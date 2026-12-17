# AI Usage Reflection

For Piece 4, I used Claude Code to help refactor the anemic Quote model created in Piece 3 into a rich domain model. I asked Claude Code to refactor the Quote entity and controller flow according to the assignment requirements. I specifically asked it to show me the diff so I could review the changes and check whether the implementation was becoming unnecessarily complicated. I reviewed the proposed changes before applying them.

I also used GitHub Copilot while writing unit tests for the Quote domain model. Copilot suggested five useful test cases: checking text length boundaries, verifying that validation error messages state the allowed limits, confirming that a new quote is not deleted, checking that SoftDelete marks a quote as deleted, and ensuring that calling SoftDelete twice does not change the expected result.

I reviewed these suggestions and included them in the test suite. I also ran the tests to verify the implementation. The final test run passed all 31 tests, including the existing Collection tests and the new Quote tests.

Using these tools helped me work more efficiently, but I treated their suggestions as something to review rather than blindly accept. I remained responsible for understanding the domain rules, reviewing the code changes, and verifying the final behaviour.
