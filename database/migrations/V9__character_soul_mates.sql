-- The pair is stored once, so any accepted relationship belongs to both characters.
-- Each character must remove its ties before it can be deleted.
CREATE TABLE character_soul_mates (
    first_character_id BIGINT NOT NULL,
    second_character_id BIGINT NOT NULL,
    started_at TIMESTAMPTZ NOT NULL,
    total_points BIGINT NOT NULL DEFAULT 0 CHECK (total_points BETWEEN 0 AND 4294967295),
    weekly_points BIGINT NOT NULL DEFAULT 0 CHECK (weekly_points BETWEEN 0 AND 4294967295),
    preview_stage_type TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (first_character_id, second_character_id),
    CONSTRAINT soul_mate_first_character FOREIGN KEY (first_character_id) REFERENCES characters (character_id) ON DELETE RESTRICT,
    CONSTRAINT soul_mate_second_character FOREIGN KEY (second_character_id) REFERENCES characters (character_id) ON DELETE RESTRICT,
    CONSTRAINT soul_mates_are_ordered CHECK (first_character_id < second_character_id)
);

CREATE INDEX character_soul_mates_by_second ON character_soul_mates (second_character_id);

CREATE TABLE character_soul_mate_invitations (
    requester_character_id BIGINT NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    target_character_id BIGINT NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    expires_at TIMESTAMPTZ NOT NULL,
    PRIMARY KEY (requester_character_id, target_character_id),
    CONSTRAINT a_character_cannot_invite_itself CHECK (requester_character_id <> target_character_id)
);

CREATE INDEX character_soul_mate_invitations_by_target ON character_soul_mate_invitations (target_character_id);

CREATE TABLE character_soul_mate_bonuses (
    character_id BIGINT NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    slot SMALLINT NOT NULL CHECK (slot IN (0, 1)),
    experience BOOLEAN NOT NULL,
    gold BOOLEAN NOT NULL,
    PRIMARY KEY (character_id, slot)
);
