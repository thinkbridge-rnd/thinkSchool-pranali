# AI Reflection – Day 2 Piece 4

## How I Used Claude Code

For this assignment, I used Claude Code as an AI-assisted development tool to understand and refactor the existing Quote entity from an anemic domain model into a rich domain model.

I first asked Claude to inspect the existing implementation and help me understand where the business logic and validation rules should reside. I then used its assistance to refactor the Quote entity by introducing a private constructor, private setters and a static `Quote.Create()` factory method.

I also asked Claude to help implement the business rules, including author and text length validation, whitespace trimming, combined validation errors, text immutability and soft deletion. We then updated the API endpoint to use the new factory method and return appropriate validation responses.

During the implementation, I also used Claude to review the repository queries and understand how EF Core global query filters could automatically exclude soft-deleted quotes.

## What I Learned

This exercise helped me understand the practical difference between anemic and rich domain models. I learned that business rules should be protected inside the domain entity rather than relying entirely on API-level validation.

I also learned how a static factory method controls object creation and prevents invalid objects from entering the application.

Another important learning was that AI-generated code should never be accepted blindly. I need to understand the proposed changes, check whether they meet the requirements, review the implementation and verify everything through builds and automated tests.

Overall, Claude helped me explore the existing codebase, understand design decisions and work through the refactoring process. The exercise improved my understanding of domain-driven design, EF Core, testing and responsible AI-assisted development.

During the refactoring, Claude suggested introducing additional validation classes and abstraction layers to separate the author and quote text validation logic. After reviewing the suggestion, I felt that this would add unnecessary complexity to the implementation. Our assignment only required the business rules to be handled inside the rich Quote domain model, which was already achieved through the `Quote.Create()` factory method. Therefore, I decided not to follow that suggestion and kept the implementation simple and focused on the assignment requirements.

I also used GitHub Copilot while writing unit tests for the Quote domain model. Copilot suggested five useful test cases: checking text length boundaries, verifying that validation error messages state the allowed limits, confirming that a new quote is not deleted, checking that SoftDelete marks a quote as deleted, and ensuring that calling SoftDelete twice does not change the expected result.

I reviewed these suggestions and included them in the test suite. I also ran the tests to verify the implementation. The final test run passed all 31 tests, including the existing Collection tests and the new Quote tests.

Using these tools helped me work more efficiently, but I treated their suggestions as something to review rather than blindly accept. I remained responsible for understanding the domain rules, reviewing the code changes, and verifying the final behaviour.
