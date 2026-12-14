-- Day 7, Piece 3: tags and categories for the set-operations exercise (SQLite).
--
-- Build order (a NEW database, quotes-day7-piece3.db):
--   1. ../piece1/schema-and-seed.sql   (unchanged: Quotes table, 31 quotes, 12 authors)
--   2. this file                        (Tags, QuoteTags, Categories, QuoteCategories)
-- The Piece 1 files and database are only read, never changed.
--
-- Categories are curated reading lists that quotes are placed in, not historical eras,
-- so one author can appear in both 'classic' and 'modern'.
--
-- Expected answers (fixed BEFORE running the queries):
--   Q1 EXCEPT    authors with quotes but no tags   -> Benjamin Franklin, Lao Tzu
--                (Mark Twain has one untagged quote, Id 22, but 3 tagged ones -> excluded)
--   Q2 INTERSECT authors in both classic and modern -> Albert Einstein, Mark Twain, Maya Angelou
--                (Confucius is in classic + inspirational only -> excluded)
--   Q3 UNION     distinct tags on classic or modern quotes (7):
--                change, design, learning, life, persistence, success, wisdom
--                classic tags = 5, modern tags = 6, in both = 4  ->  5 + 6 - 4 = 7
--                'courage' appears only on other quotes and 'humour' on none -> excluded

PRAGMA foreign_keys = ON;

CREATE TABLE "Tags" (
    "Id"   INTEGER NOT NULL CONSTRAINT "PK_Tags" PRIMARY KEY,
    "Name" TEXT    NOT NULL CONSTRAINT "UQ_Tags_Name" UNIQUE
);

CREATE TABLE "QuoteTags" (
    "QuoteId" INTEGER NOT NULL CONSTRAINT "FK_QuoteTags_Quotes" REFERENCES "Quotes" ("Id") ON DELETE CASCADE,
    "TagId"   INTEGER NOT NULL CONSTRAINT "FK_QuoteTags_Tags"   REFERENCES "Tags" ("Id")   ON DELETE CASCADE,
    CONSTRAINT "PK_QuoteTags" PRIMARY KEY ("QuoteId", "TagId")
);

CREATE TABLE "Categories" (
    "Id"   INTEGER NOT NULL CONSTRAINT "PK_Categories" PRIMARY KEY,
    "Name" TEXT    NOT NULL CONSTRAINT "UQ_Categories_Name" UNIQUE
);

CREATE TABLE "QuoteCategories" (
    "QuoteId"    INTEGER NOT NULL CONSTRAINT "FK_QuoteCategories_Quotes"     REFERENCES "Quotes" ("Id")     ON DELETE CASCADE,
    "CategoryId" INTEGER NOT NULL CONSTRAINT "FK_QuoteCategories_Categories" REFERENCES "Categories" ("Id") ON DELETE CASCADE,
    CONSTRAINT "PK_QuoteCategories" PRIMARY KEY ("QuoteId", "CategoryId")
);

-- Indexes for the second column of each link table (the PK already covers the first).
CREATE INDEX "IX_QuoteTags_TagId" ON "QuoteTags" ("TagId");
CREATE INDEX "IX_QuoteCategories_CategoryId" ON "QuoteCategories" ("CategoryId");

INSERT INTO "Tags" ("Id", "Name") VALUES
(1, 'wisdom'),
(2, 'learning'),
(3, 'change'),
(4, 'courage'),
(5, 'life'),
(6, 'success'),
(7, 'design'),
(8, 'persistence'),
(9, 'humour');          -- deliberately unused

INSERT INTO "Categories" ("Id", "Name") VALUES
(1, 'classic'),
(2, 'modern'),
(3, 'inspirational');   -- a third list, to prove Q2 and Q3 only use classic and modern

-- 38 quote-tag links. Untagged on purpose: 13 (Lao Tzu), 18 (Benjamin Franklin),
-- 22 (Mark Twain, his other three quotes are tagged).
INSERT INTO "QuoteTags" ("QuoteId", "TagId") VALUES
(1, 1), (1, 2),     -- Einstein: Imagination...           wisdom, learning
(2, 5),             -- Angelou:  untold story              life
(3, 6), (3, 8),     -- Twain:    getting ahead             success, persistence
(4, 5),             -- Wilde:    be yourself               life
(5, 8),             -- Confucius: how slowly you go        persistence
(6, 4), (6, 8),     -- Mandela:  impossible until done     courage, persistence
(7, 5), (7, 8),     -- Einstein: riding a bicycle          life, persistence
(8, 6),             -- Jobs:     stay hungry               success
(9, 4), (9, 2),     -- Curie:    nothing to be feared      courage, learning
(10, 3),            -- Gandhi:   be the change             change
(11, 5),            -- Lincoln:  be a good one             life
(12, 6),            -- Angelou:  nothing will work         success
(14, 1),            -- Twain:    kindness                  wisdom
(15, 2),            -- Einstein: never made a mistake      learning
(16, 1), (16, 2),   -- Confucius: real knowledge           wisdom, learning
(17, 1),            -- Wilde:    experience                wisdom
(19, 2), (19, 3),   -- Mandela:  education                 learning, change
(20, 3),            -- Angelou:  change your attitude      change
(21, 7),            -- Jobs:     design is how it works    design
(23, 2),            -- Twain:    the man who does not read learning
(24, 2),            -- Curie:    curious about ideas       learning
(25, 4),            -- Gandhi:   forgiveness               courage
(26, 8), (26, 4),   -- Confucius: rising every time        persistence, courage
(27, 8),            -- Lincoln:  slow walker               persistence
(28, 3), (28, 5),   -- Angelou:  the butterfly             change, life
(29, 5),            -- Wilde:    to live                   life
(30, 6),            -- Einstein: man of value              success
(31, 2), (31, 1);   -- Einstein: stop questioning          learning, wisdom

-- 20 quote-category links.
INSERT INTO "QuoteCategories" ("QuoteId", "CategoryId") VALUES
-- classic (8)
(1, 1),   -- Einstein
(2, 1),   -- Angelou
(3, 1),   -- Twain
(22, 1),  -- Twain (untagged quote: in classic, adds no tags)
(4, 1),   -- Wilde
(5, 1),   -- Confucius
(16, 1),  -- Confucius
(11, 1),  -- Lincoln
-- modern (6)
(31, 2),  -- Einstein
(28, 2),  -- Angelou
(23, 2),  -- Twain
(21, 2),  -- Jobs
(8, 2),   -- Jobs
(24, 2),  -- Curie
-- inspirational (6)
(6, 3),   -- Mandela
(10, 3),  -- Gandhi
(13, 3),  -- Lao Tzu
(26, 3),  -- Confucius
(30, 3),  -- Einstein
(20, 3);  -- Angelou
