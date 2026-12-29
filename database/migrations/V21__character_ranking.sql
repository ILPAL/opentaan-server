-- The ranking of characters, as its last update made it.
--
-- A row holds what the ranking says until the next update, whatever its character does
-- meanwhile: its place, the place it had before, and the experience it was ranked with. Its
-- level follows from that experience. A character made since the last update has no row, and
-- one that is deleted takes its row along and leaves its place empty until the next update.
CREATE TABLE character_ranks (
    character_id   BIGINT  PRIMARY KEY REFERENCES characters (character_id) ON DELETE CASCADE,
    place          INTEGER NOT NULL CHECK (place >= 1),
    -- NULL for a character that was not in the ranking before.
    previous_place INTEGER CHECK (previous_place >= 1),
    experience     BIGINT  NOT NULL CHECK (experience BETWEEN 0 AND 4294967295),
    -- Checked at the end of an update, in which characters take each other's places.
    CONSTRAINT one_character_to_a_place UNIQUE (place) DEFERRABLE INITIALLY DEFERRED
);

-- When each ranking was last updated, so that a server starting again knows whether it
-- missed an update, and of two that begin the same update only one makes it.
CREATE TABLE ranking_updates (
    ranking    TEXT        PRIMARY KEY CHECK (ranking = 'characters'),
    updated_at TIMESTAMPTZ NOT NULL
);
