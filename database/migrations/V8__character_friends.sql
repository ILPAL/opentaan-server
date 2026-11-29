-- Each relationship has one record in each character's list. The records have
-- their own wire IDs, which stay the same as a request is accepted or a friend
-- is blocked. The game server changes the pair in one transaction.
CREATE TABLE character_friends (
    record_id           BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY CHECK (record_id BETWEEN 1 AND 4294967295),
    owner_character_id  BIGINT   NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    friend_character_id BIGINT  NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    relationship       SMALLINT NOT NULL CHECK (relationship IN (0, 4, 5, 6)),
    CONSTRAINT character_friend_pairs_are_unique UNIQUE (owner_character_id, friend_character_id),
    CONSTRAINT a_character_cannot_friend_itself CHECK (owner_character_id <> friend_character_id)
);

CREATE INDEX character_friends_by_friend ON character_friends (friend_character_id);
