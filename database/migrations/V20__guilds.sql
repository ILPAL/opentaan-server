-- Guilds, their members, and when a character last left one.
--
-- A guild has exactly one master, who is one of its members: the guild's row names it, and
-- the key that checks it waits for the end of the transaction, as a guild and its first
-- member each need the other. A character is in one guild at most, being the key of its
-- membership, and must leave it before it can be deleted.
--
-- Names are unique on the key the game server computes for them, as characters' are.
CREATE TABLE guilds (
    guild_id            BIGINT      GENERATED ALWAYS AS IDENTITY PRIMARY KEY CHECK (guild_id BETWEEN 1 AND 4294967295),
    -- What the client takes as a guild's name, and as a notice.
    name                TEXT        NOT NULL CHECK (char_length(name) BETWEEN 4 AND 18),
    name_key            TEXT        NOT NULL,
    notice              TEXT        NOT NULL DEFAULT '' CHECK (char_length(notice) <= 100),
    master_character_id BIGINT      NOT NULL,
    points              BIGINT      NOT NULL DEFAULT 0 CHECK (points BETWEEN 0 AND 4294967295),
    founded_at          TIMESTAMPTZ NOT NULL,
    CONSTRAINT guild_names_are_unique UNIQUE (name_key)
);

CREATE TABLE guild_members (
    character_id BIGINT      PRIMARY KEY,
    guild_id     BIGINT      NOT NULL REFERENCES guilds (guild_id) ON DELETE RESTRICT,
    -- Whether the member is an officer. Of the master, the guild's row says all there is.
    is_officer   BOOLEAN     NOT NULL DEFAULT FALSE,
    joined_at    TIMESTAMPTZ NOT NULL,
    CONSTRAINT guild_member_character FOREIGN KEY (character_id) REFERENCES characters (character_id) ON DELETE RESTRICT,
    CONSTRAINT members_by_guild UNIQUE (guild_id, character_id)
);

ALTER TABLE guilds
    ADD CONSTRAINT the_master_is_a_member FOREIGN KEY (guild_id, master_character_id)
        REFERENCES guild_members (guild_id, character_id) DEFERRABLE INITIALLY DEFERRED;

-- Only a character that left by its own choice has a row, for how long it must wait to
-- join a guild again. One that was expelled need not wait.
CREATE TABLE guild_departures (
    character_id BIGINT      PRIMARY KEY REFERENCES characters (character_id) ON DELETE CASCADE,
    left_at      TIMESTAMPTZ NOT NULL
);
