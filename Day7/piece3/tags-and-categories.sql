-- Day 7, Piece 3: Tags and Categories for the set-operation queries.
-- Database: Day7/QuotesApi/quotes.db (the real Quotes API database, 22 quotes from seed.sql).
--
-- Plain SQL tables, NOT part of the EF Core model:
--   * no entity classes and no migrations describe them; the API does not read them;
--   * EF Core only checks __EFMigrationsHistory, so the API still starts normally;
--   * a future migration that creates tables with these names would fail.
--
-- The Quotes table is only READ (referenced by foreign keys); no quote is inserted,
-- updated or deleted.
--
-- Safe to rerun: the script drops and recreates ONLY its own four tables, inside one
-- transaction, so every run ends in the same state. Any manual changes to these four
-- tables are lost on a rerun.
--
-- Foreign keys use ON DELETE CASCADE towards Quotes. EF Core turns foreign-key
-- enforcement on for its connections, so without CASCADE the API's
-- DELETE /api/quotes/{id} would fail for a quote that has tags or categories.
-- With CASCADE, deleting a quote also removes its tag and category links.
--
-- Expected answers (worked out from the data below):
--   Q1 EXCEPT    authors with quotes but no tags      -> Marcus Aurelius, Oscar Wilde
--   Q2 INTERSECT authors in both classic and modern   -> Albert Einstein, Mark Twain
--   Q3 UNION     distinct tags of classic and modern  -> courage, kindness, learning,
--                                                       persistence, success, wisdom (6)

-- Enforcement is per connection and cannot change inside a transaction, so it comes first.
PRAGMA foreign_keys = ON;

BEGIN TRANSACTION;

-- Children first, so dropping never breaks a foreign key.
DROP TABLE IF EXISTS "QuoteCategories";
DROP TABLE IF EXISTS "QuoteTags";
DROP TABLE IF EXISTS "Categories";
DROP TABLE IF EXISTS "Tags";

CREATE TABLE "Tags" (
    "Id"   INTEGER NOT NULL CONSTRAINT "PK_Tags" PRIMARY KEY,
    "Name" TEXT    NOT NULL COLLATE NOCASE
           CONSTRAINT "UQ_Tags_Name" UNIQUE
           CONSTRAINT "CK_Tags_Name" CHECK (length(trim("Name")) > 0)
);

CREATE TABLE "Categories" (
    "Id"   INTEGER NOT NULL CONSTRAINT "PK_Categories" PRIMARY KEY,
    "Name" TEXT    NOT NULL COLLATE NOCASE
           CONSTRAINT "UQ_Categories_Name" UNIQUE
           CONSTRAINT "CK_Categories_Name" CHECK (length(trim("Name")) > 0)
);

-- Many-to-many: a quote can have many tags, a tag many quotes.
-- The composite primary key stops the same pair being stored twice.
CREATE TABLE "QuoteTags" (
    "QuoteId" INTEGER NOT NULL,
    "TagId"   INTEGER NOT NULL,
    CONSTRAINT "PK_QuoteTags" PRIMARY KEY ("QuoteId", "TagId"),
    CONSTRAINT "FK_QuoteTags_Quotes" FOREIGN KEY ("QuoteId") REFERENCES "Quotes" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_QuoteTags_Tags"   FOREIGN KEY ("TagId")   REFERENCES "Tags" ("Id")   ON DELETE CASCADE
);

-- Many-to-many: a quote can be in several categories (quote 9 is in two).
CREATE TABLE "QuoteCategories" (
    "QuoteId"    INTEGER NOT NULL,
    "CategoryId" INTEGER NOT NULL,
    CONSTRAINT "PK_QuoteCategories" PRIMARY KEY ("QuoteId", "CategoryId"),
    CONSTRAINT "FK_QuoteCategories_Quotes"     FOREIGN KEY ("QuoteId")    REFERENCES "Quotes" ("Id")     ON DELETE CASCADE,
    CONSTRAINT "FK_QuoteCategories_Categories" FOREIGN KEY ("CategoryId") REFERENCES "Categories" ("Id") ON DELETE CASCADE
);

-- The primary keys already index QuoteId first; these support lookups from the other side.
CREATE INDEX "IX_QuoteTags_TagId"             ON "QuoteTags" ("TagId");
CREATE INDEX "IX_QuoteCategories_CategoryId"  ON "QuoteCategories" ("CategoryId");

INSERT INTO "Tags" ("Id", "Name") VALUES
    (1, 'wisdom'),
    (2, 'learning'),
    (3, 'success'),
    (4, 'courage'),
    (5, 'kindness'),
    (6, 'persistence'),
    (7, 'change'),       -- used only on quote 12, which is in neither classic nor modern
    (8, 'truth'),        -- used only on quote 8, which has no category
    (9, 'humour');       -- unused

INSERT INTO "Categories" ("Id", "Name") VALUES
    (1, 'classic'),
    (2, 'modern'),
    (3, 'inspirational');  -- a third category, so "not classic or modern" is tested

-- 22 tag links on 16 quotes. Untagged quotes: 11 (Twain), 15 (Angelou),
-- 19 and 20 (Marcus Aurelius: no tags at all), 21 and 22 (Oscar Wilde: no tags at all).
INSERT INTO "QuoteTags" ("QuoteId", "TagId") VALUES
    -- Albert Einstein: all 6 quotes tagged
    (1, 1), (1, 2),          -- Imagination is more important than knowledge.        wisdom, learning
    (2, 2),                  -- Life is like riding a bicycle...                     learning
    (3, 3), (3, 1),          -- Try not to become a man of success...                success, wisdom
    (4, 2), (4, 4),          -- Anyone who has never made a mistake...               learning, courage
    (5, 2),                  -- The important thing is not to stop questioning.      learning
    (6, 4),                  -- Weakness of attitude becomes weakness of character.  courage
    -- Mark Twain: 4 of 5 tagged (11 untagged)
    (7, 3),                  -- The secret of getting ahead...                       success
    (8, 1), (8, 8),          -- If you tell the truth...                             wisdom, truth
    (9, 5),                  -- Kindness is the language...                          kindness
    (10, 4),                 -- Courage is resistance to fear...                     courage
    -- Maya Angelou: 3 of 4 tagged (15 untagged)
    (12, 7),                 -- We delight in the beauty of the butterfly...         change
    (13, 5),                 -- Try to be a rainbow in someone's cloud.              kindness
    (14, 6), (14, 4),        -- You will face many defeats in life...                persistence, courage
    -- Confucius: all 3 tagged
    (16, 6),                 -- It does not matter how slowly you go...              persistence
    (17, 1), (17, 2),        -- Real knowledge is to know the extent...              wisdom, learning
    (18, 6);                 -- Our greatest glory is not in never falling...        persistence

-- 15 category links on 14 quotes (quote 9 is in both classic and modern).
--   classic:       Einstein 1, 3; Twain 9; Confucius 16, 17; Marcus Aurelius 19
--   modern:        Einstein 5; Twain 9, 10; Angelou 13, 14
--   inspirational: Einstein 6; Angelou 12; Oscar Wilde 21, 22
-- Authors: both classic and modern = Einstein, Twain; classic only = Confucius, Marcus Aurelius;
--          modern only = Angelou (also inspirational); neither = Oscar Wilde (inspirational only).
INSERT INTO "QuoteCategories" ("QuoteId", "CategoryId") VALUES
    (1, 1), (3, 1), (9, 1), (16, 1), (17, 1), (19, 1),
    (5, 2), (9, 2), (10, 2), (13, 2), (14, 2),
    (6, 3), (12, 3), (21, 3), (22, 3);

COMMIT;
