# Why a Rich Domain Model?

In the anemic model, the Quote class mainly stored data.The validation rules were handled outside the entity.This meant developers had to remember to validate data before saving it.

With the rich model, the Quote entity takes responsibility for its own rules. I introduced a private constructor and private setters to control object creation. The `Quote.Create()` method validates the author and quote text before creating an object. It also trims unnecessary spaces and returns all validation errors together.

For example, imagine an import job creating a quote with an empty author. In the anemic model, it could save invalid data if validation was forgotten. In the rich model, it must use `Quote.Create()`, which rejects the invalid author.

I also added text immutability and a `SoftDelete()` method. This keeps important business rules inside the entity. Overall, the rich model makes the code safer and reduces the chances of invalid data entering the database.
