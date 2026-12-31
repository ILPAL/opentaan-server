-- What each claim of a quest's reward gave, written in the same transaction as the reward.
--
-- A claim names its account, character and quest by id, with no foreign key, so that what
-- was given stays on record when they are gone. A quest is claimed once each time it is
-- given: a daily one is given again the next day, at another moment.
--
-- Experience and gold are what the claim paid in all, a chosen reward and the doubling of a
-- daily quest among it, before the most a character can have cut it short.
CREATE TABLE character_quest_claims (
    claim_id      BIGINT      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    account_id    BIGINT      NOT NULL,
    character_id  BIGINT      NOT NULL,
    quest_id      BIGINT      NOT NULL CHECK (quest_id BETWEEN 1 AND 4294967295),
    taken_at      TIMESTAMPTZ NOT NULL,
    doubled       BOOLEAN     NOT NULL,
    experience    BIGINT      NOT NULL CHECK (experience BETWEEN 0 AND 4294967295),
    gold          BIGINT      NOT NULL CHECK (gold BETWEEN 0 AND 4294967295),
    claimed_at    TIMESTAMPTZ NOT NULL,
    CONSTRAINT one_claim_each_time_it_is_given UNIQUE (character_id, quest_id, taken_at)
);

CREATE INDEX character_quest_claims_by_character ON character_quest_claims (character_id, claimed_at);

-- The items a claim gave, in the order they were given.
CREATE TABLE character_quest_claim_items (
    claim_id    BIGINT      NOT NULL REFERENCES character_quest_claims (claim_id),
    line        SMALLINT    NOT NULL CHECK (line >= 0),
    item_id     BIGINT      NOT NULL CHECK (item_id BETWEEN 1 AND 4294967295),
    quantity    INTEGER     NOT NULL CHECK (quantity BETWEEN 1 AND 65535),
    expires_at  TIMESTAMPTZ,
    PRIMARY KEY (claim_id, line)
);
