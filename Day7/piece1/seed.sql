-- Day 7 Piece 1 (Joins and CTEs): sample quotes for the real Quotes API database.
--
-- Target:   Day7/QuotesApi/quotes.db  (created by the EF Core migrations; all 7 applied)
-- Table:    Quotes (Id, Author, Text, CreatedByUserId, CreatedAt) - no other table is touched.
-- Run once: on an empty Quotes table. The explicit Ids make a second run fail on the
--           primary key instead of silently inserting duplicates.
--
-- CreatedAt values
--   * All UTC, written in the same text format EF Core uses for DateTimeOffset on SQLite:
--     'yyyy-MM-dd HH:mm:ss[.fraction]+00:00'. The API reads them back as DateTimeOffset.
--   * All earlier than the migration default '2026-12-14 00:00:00+00:00', so no seeded quote
--     can be confused with a row that was back-filled by the AddQuoteCreatedAt migration.
--
-- CreatedByUserId is NULL: these are sample rows, not quotes created by a signed-in user
-- (the API's own comment calls NULL "created before ownership was tracked").
--
-- Authors are written exactly the same way on every row, so GROUP BY Author is reliable.
-- Texts are 3-1000 characters and authors 2-100 characters, the limits the POST endpoint enforces.
--
-- Test cases built into the data
--   Counts       Einstein 6, Twain 5, Angelou 4, Confucius 3, Marcus Aurelius 2, Oscar Wilde 2.
--                The last two share a count, so ordering by count needs a second key (Author).
--   Tie          Einstein Ids 5 and 6 share the exact latest timestamp: Id DESC must pick Id 6.
--   Id != time   Twain's highest Id (11) is his OLDEST quote; his latest is Id 8.
--                A query that orders by Id instead of CreatedAt picks the wrong row.
--   One second   Angelou Id 15 (23:59:59) is one second before Id 14 (00:00:00 next day);
--                the later date wins even though Id 15 is higher.
--   Fraction     Confucius Id 17 ('08:30:00.5') is half a second after Id 18 ('08:30:00').
--                EF writes fractional seconds this way; text ordering must still put Id 17 last.
--   Partitions   Marcus Aurelius Id 20 and Oscar Wilde Id 21 share a timestamp. They are
--                different authors, so each must still be its own author's latest quote.
--
-- Expected latest quote per author (CreatedAt DESC, Id DESC):
--   Albert Einstein  -> Id 6   2026-11-28 18:45:00+00:00  (tie with Id 5)
--   Mark Twain       -> Id 8   2026-12-05 16:20:00+00:00
--   Maya Angelou     -> Id 14  2026-12-01 00:00:00+00:00
--   Confucius        -> Id 17  2026-11-20 08:30:00.5+00:00
--   Marcus Aurelius  -> Id 20  2026-11-25 12:00:00+00:00
--   Oscar Wilde      -> Id 21  2026-11-25 12:00:00+00:00

BEGIN TRANSACTION;

INSERT INTO Quotes (Id, Author, Text, CreatedByUserId, CreatedAt) VALUES
    -- Albert Einstein: 6 quotes; latest timestamp shared by Ids 5 and 6
    (1,  'Albert Einstein', 'Imagination is more important than knowledge.',                                     NULL, '2026-10-02 09:00:00+00:00'),
    (2,  'Albert Einstein', 'Life is like riding a bicycle. To keep your balance you must keep moving.',         NULL, '2026-10-15 14:30:00+00:00'),
    (3,  'Albert Einstein', 'Try not to become a man of success, but rather try to become a man of value.',      NULL, '2026-11-03 08:15:00+00:00'),
    (4,  'Albert Einstein', 'Anyone who has never made a mistake has never tried anything new.',                NULL, '2026-11-10 10:00:00+00:00'),
    (5,  'Albert Einstein', 'The important thing is not to stop questioning.',                                   NULL, '2026-11-28 18:45:00+00:00'),
    (6,  'Albert Einstein', 'Weakness of attitude becomes weakness of character.',                               NULL, '2026-11-28 18:45:00+00:00'),

    -- Mark Twain: 5 quotes; Ids are NOT in time order (Id 11 is the oldest, Id 8 the latest)
    (7,  'Mark Twain', 'The secret of getting ahead is getting started.',                                        NULL, '2026-10-05 07:30:00+00:00'),
    (8,  'Mark Twain', 'If you tell the truth, you don''t have to remember anything.',                           NULL, '2026-12-05 16:20:00+00:00'),
    (9,  'Mark Twain', 'Kindness is the language which the deaf can hear and the blind can see.',                NULL, '2026-10-20 11:00:00+00:00'),
    (10, 'Mark Twain', 'Courage is resistance to fear, mastery of fear, not absence of fear.',                   NULL, '2026-11-12 19:05:00+00:00'),
    (11, 'Mark Twain', 'The man who does not read has no advantage over the man who cannot read.',               NULL, '2026-10-01 06:00:00+00:00'),

    -- Maya Angelou: 4 quotes; latest (Id 14) is one second after Id 15, across midnight
    (12, 'Maya Angelou', 'We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty.', NULL, '2026-10-08 13:45:00+00:00'),
    (13, 'Maya Angelou', 'Try to be a rainbow in someone''s cloud.',                                             NULL, '2026-11-18 09:30:00+00:00'),
    (14, 'Maya Angelou', 'You will face many defeats in life, but never let yourself be defeated.',              NULL, '2026-12-01 00:00:00+00:00'),
    (15, 'Maya Angelou', 'Nothing will work unless you do.',                                                     NULL, '2026-11-30 23:59:59+00:00'),

    -- Confucius: 3 quotes; latest (Id 17) is half a second after Id 18
    (16, 'Confucius', 'It does not matter how slowly you go as long as you do not stop.',                        NULL, '2026-10-12 06:45:00+00:00'),
    (17, 'Confucius', 'Real knowledge is to know the extent of one''s ignorance.',                               NULL, '2026-11-20 08:30:00.5+00:00'),
    (18, 'Confucius', 'Our greatest glory is not in never falling, but in rising every time we fall.',           NULL, '2026-11-20 08:30:00+00:00'),

    -- Marcus Aurelius: 2 quotes; latest shares its timestamp with Oscar Wilde's latest
    (19, 'Marcus Aurelius', 'The happiness of your life depends upon the quality of your thoughts.',             NULL, '2026-10-25 17:00:00+00:00'),
    (20, 'Marcus Aurelius', 'Waste no more time arguing about what a good man should be. Be one.',               NULL, '2026-11-25 12:00:00+00:00'),

    -- Oscar Wilde: 2 quotes; same count as Marcus Aurelius
    (21, 'Oscar Wilde', 'To love oneself is the beginning of a lifelong romance.',                               NULL, '2026-11-25 12:00:00+00:00'),
    (22, 'Oscar Wilde', 'Experience is the name everyone gives to their mistakes.',                              NULL, '2026-10-30 20:10:00+00:00');

COMMIT;
