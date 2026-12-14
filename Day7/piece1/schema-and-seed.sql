-- Day 7, Piece 1: schema and sample data (SQLite)
-- The Quotes table matches the Week 1 Quotes API schema
-- (Day5/piece2/QuotesApi migrations): Id, Author, Text, CreatedByUserId.
-- Rows are inserted in mixed order, so each author's latest quote
-- (highest Id) is not simply their last line in this file block.
-- Quotes are popular sample data; attributions are not verified sources.

DROP TABLE IF EXISTS "Quotes";

CREATE TABLE "Quotes" (
    "Id"              INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "Author"          TEXT    NOT NULL,
    "Text"            TEXT    NOT NULL,
    "CreatedByUserId" TEXT    NULL
);

INSERT INTO "Quotes" ("Author", "Text", "CreatedByUserId") VALUES
('Albert Einstein',  'Imagination is more important than knowledge.', NULL),
('Maya Angelou',     'There is no greater agony than bearing an untold story inside you.', NULL),
('Mark Twain',       'The secret of getting ahead is getting started.', NULL),
('Oscar Wilde',      'Be yourself; everyone else is already taken.', NULL),
('Confucius',        'It does not matter how slowly you go as long as you do not stop.', NULL),
('Nelson Mandela',   'It always seems impossible until it''s done.', NULL),
('Albert Einstein',  'Life is like riding a bicycle. To keep your balance you must keep moving.', '1'),
('Steve Jobs',       'Stay hungry, stay foolish.', NULL),
('Marie Curie',      'Nothing in life is to be feared, it is only to be understood.', NULL),
('Mahatma Gandhi',   'Be the change that you wish to see in the world.', NULL),
('Abraham Lincoln',  'Whatever you are, be a good one.', NULL),
('Maya Angelou',     'Nothing will work unless you do.', '1'),
('Lao Tzu',          'A journey of a thousand miles begins with a single step.', NULL),
('Mark Twain',       'Kindness is the language which the deaf can hear and the blind can see.', '1'),
('Albert Einstein',  'A person who never made a mistake never tried anything new.', NULL),
('Confucius',        'Real knowledge is to know the extent of one''s ignorance.', '1'),
('Oscar Wilde',      'Experience is simply the name we give our mistakes.', NULL),
('Benjamin Franklin','Well done is better than well said.', NULL),
('Nelson Mandela',   'Education is the most powerful weapon which you can use to change the world.', '1'),
('Maya Angelou',     'If you don''t like something, change it. If you can''t change it, change your attitude.', NULL),
('Steve Jobs',       'Design is not just what it looks like and feels like. Design is how it works.', '1'),
('Mark Twain',       'Whenever you find yourself on the side of the majority, it is time to pause and reflect.', NULL),
('Albert Einstein',  'Try not to become a man of success, but rather try to become a man of value.', '1'),
('Marie Curie',      'Be less curious about people and more curious about ideas.', '1'),
('Mahatma Gandhi',   'The weak can never forgive. Forgiveness is the attribute of the strong.', NULL),
('Confucius',        'Our greatest glory is not in never falling, but in rising every time we fall.', NULL),
('Abraham Lincoln',  'I am a slow walker, but I never walk back.', '1'),
('Maya Angelou',     'We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty.', NULL),
('Oscar Wilde',      'To live is the rarest thing in the world. Most people exist, that is all.', '1'),
('Mark Twain',       'The man who does not read has no advantage over the man who cannot read.', NULL),
('Albert Einstein',  'The important thing is not to stop questioning.', NULL);
