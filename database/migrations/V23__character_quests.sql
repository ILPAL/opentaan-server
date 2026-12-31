-- The quests each character was given, how each of them stands, and how far it has got.
--
-- What a quest is, its goals and its rewards, is in the host's own file of quests, so a
-- quest is kept as which of those it is, by the id the file gives it. A quest the host
-- takes out of the file stays here, and goes on where it was if it is put back.
--
-- A character has a quest once, however often it is given: a daily quest given again is the
-- same row, taken anew. Active is one it has now, claimed one whose reward it was given, and
-- dropped one its player gave up; ended_at is when it stopped being active.
CREATE TABLE character_quests (
    character_id  BIGINT      NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    quest_id      BIGINT      NOT NULL CONSTRAINT quest_fits_the_client CHECK (quest_id BETWEEN 1 AND 4294967295),
    state         TEXT        NOT NULL CONSTRAINT quest_state_is_known CHECK (state IN ('active', 'claimed', 'dropped')),
    taken_at      TIMESTAMPTZ NOT NULL,
    ended_at      TIMESTAMPTZ,
    PRIMARY KEY (character_id, quest_id),
    CONSTRAINT only_an_active_quest_has_not_ended CHECK ((state = 'active') = (ended_at IS NULL))
);

-- How often a character has done what each goal of a quest asks. A goal is known by its
-- place in the quest's list, from 0, and has no row until it is begun. The rows go with
-- their quest. The level a quest asks for is not counted here: the character has it.
CREATE TABLE character_quest_goals (
    character_id  BIGINT   NOT NULL,
    quest_id      BIGINT   NOT NULL,
    goal          SMALLINT NOT NULL CONSTRAINT goal_is_in_the_list CHECK (goal BETWEEN 0 AND 7),
    count         INTEGER  NOT NULL CONSTRAINT count_fits_the_client CHECK (count BETWEEN 1 AND 65535),
    PRIMARY KEY (character_id, quest_id, goal),
    FOREIGN KEY (character_id, quest_id) REFERENCES character_quests (character_id, quest_id) ON DELETE CASCADE
);
