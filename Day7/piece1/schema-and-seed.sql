-- Day 7, Piece 1: schema and sample data (SQLite)
-- The Quotes table matches the Week 1 Quotes API schema
-- (Day5/piece2/QuotesApi migrations): Id, Author, Text, CreatedByUserId,
-- plus a practice-only CreatedAt column. CreatedAt does NOT exist in the API.
--
-- Sample-data rules:
-- - CreatedAt is invented sample data, stored as ISO-8601 UTC text.
-- - Timestamps never go backwards: a higher Id never has an earlier CreatedAt.
-- - Ids 30 and 31 (both Albert Einstein) share the same CreatedAt, as if they
--   were imported in one batch. This tie is deliberate: it proves that
--   "Id DESC" breaks ties when two quotes have the same timestamp.
-- - Rows are inserted in mixed author order, with uneven gaps between quotes.
-- Quotes are popular sample data; attributions are not verified sources.

DROP TABLE IF EXISTS "Quotes";

CREATE TABLE "Quotes" (
    "Id"              INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "Author"          TEXT    NOT NULL,
    "Text"            TEXT    NOT NULL,
    "CreatedByUserId" TEXT    NULL,
    "CreatedAt"       TEXT    NOT NULL
);

INSERT INTO "Quotes" ("Author", "Text", "CreatedByUserId", "CreatedAt") VALUES
('Albert Einstein',  'Imagination is more important than knowledge.', NULL, '2026-01-05 09:15:00'),
('Maya Angelou',     'There is no greater agony than bearing an untold story inside you.', NULL, '2026-01-06 14:40:00'),
('Mark Twain',       'The secret of getting ahead is getting started.', NULL, '2026-01-09 08:05:00'),
('Oscar Wilde',      'Be yourself; everyone else is already taken.', NULL, '2026-01-14 19:30:00'),
('Confucius',        'It does not matter how slowly you go as long as you do not stop.', NULL, '2026-01-20 11:00:00'),
('Nelson Mandela',   'It always seems impossible until it''s done.', NULL, '2026-02-02 16:45:00'),
('Albert Einstein',  'Life is like riding a bicycle. To keep your balance you must keep moving.', '1', '2026-02-03 10:20:00'),
('Steve Jobs',       'Stay hungry, stay foolish.', NULL, '2026-02-17 13:10:00'),
('Marie Curie',      'Nothing in life is to be feared, it is only to be understood.', NULL, '2026-03-01 09:00:00'),
('Mahatma Gandhi',   'Be the change that you wish to see in the world.', NULL, '2026-03-04 18:25:00'),
('Abraham Lincoln',  'Whatever you are, be a good one.', NULL, '2026-03-21 07:50:00'),
('Maya Angelou',     'Nothing will work unless you do.', '1', '2026-04-02 12:30:00'),
('Lao Tzu',          'A journey of a thousand miles begins with a single step.', NULL, '2026-04-03 08:15:00'),
('Mark Twain',       'Kindness is the language which the deaf can hear and the blind can see.', '1', '2026-04-18 15:05:00'),
('Albert Einstein',  'A person who never made a mistake never tried anything new.', NULL, '2026-05-06 10:45:00'),
('Confucius',        'Real knowledge is to know the extent of one''s ignorance.', '1', '2026-05-07 21:10:00'),
('Oscar Wilde',      'Experience is simply the name we give our mistakes.', NULL, '2026-05-29 09:35:00'),
('Benjamin Franklin','Well done is better than well said.', NULL, '2026-06-10 14:00:00'),
('Nelson Mandela',   'Education is the most powerful weapon which you can use to change the world.', '1', '2026-06-11 11:20:00'),
('Maya Angelou',     'If you don''t like something, change it. If you can''t change it, change your attitude.', NULL, '2026-07-01 08:40:00'),
('Steve Jobs',       'Design is not just what it looks like and feels like. Design is how it works.', '1', '2026-07-15 17:55:00'),
('Mark Twain',       'Whenever you find yourself on the side of the majority, it is time to pause and reflect.', NULL, '2026-07-16 09:05:00'),
('Mark Twain',       'The man who does not read has no advantage over the man who cannot read.', NULL, '2026-07-16 16:30:00'),
('Marie Curie',      'Be less curious about people and more curious about ideas.', '1', '2026-08-04 10:10:00'),
('Mahatma Gandhi',   'The weak can never forgive. Forgiveness is the attribute of the strong.', NULL, '2026-08-22 13:45:00'),
('Confucius',        'Our greatest glory is not in never falling, but in rising every time we fall.', NULL, '2026-09-09 09:20:00'),
('Abraham Lincoln',  'I am a slow walker, but I never walk back.', '1', '2026-09-30 15:00:00'),
('Maya Angelou',     'We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty.', NULL, '2026-10-14 11:30:00'),
('Oscar Wilde',      'To live is the rarest thing in the world. Most people exist, that is all.', '1', '2026-10-27 18:15:00'),
('Albert Einstein',  'Try not to become a man of success, but rather try to become a man of value.', '1', '2026-11-10 10:00:00'),
('Albert Einstein',  'The important thing is not to stop questioning.', NULL, '2026-11-10 10:00:00');
