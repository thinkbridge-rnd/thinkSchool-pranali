# Why a rich `Quote`?

**What did the rich model buy me that the anemic one didn't?**

- Before: `Quote` was just public properties. Anyone could write `new Quote { Author = "" }`.
- Before: Anyone could change `Text` after the quote was saved.
- Before: The length rules lived only in the POST endpoint. Other code could skip them.
- Before: Delete removed the row forever.
- After: `Quote` has a private constructor and private setters.
- After: The only way to make a quote is `Quote.Create(author, text)`.
- After: `Create` checks author 1-200 and text 1-1000. It returns the quote or an error. It does not throw.
- After: `Text` cannot change after creation. Nothing in the public API can change it.
- After: `SoftDelete()` only sets `IsDeleted`. The row stays in the database. The API shows 404.

**Bug scenario**

- Imagine a future import job that does `new Quote { Author = "", Text = "Hi" }` and saves it.
- The anemic version accepts it. Only the POST endpoint checked the input.
- A quote with no author gets into the database and appears in the list.
- The rich version catches it. That code does not compile, and `Create` returns an error for an empty author.
