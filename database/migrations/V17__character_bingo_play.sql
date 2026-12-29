-- The cells of each bingo card its character has filled, and what each completed card gave.
--
-- A cell is filled once, with all it takes at a time, so a row says it is full. A free cell
-- is full from the start and has none. The rows go with their card.
CREATE TABLE character_bingo_cells (
    card_id    BIGINT      NOT NULL REFERENCES character_bingo_cards (card_id) ON DELETE CASCADE,
    position   SMALLINT    NOT NULL CONSTRAINT position_is_on_the_card CHECK (position BETWEEN 0 AND 24),
    filled_at  TIMESTAMPTZ NOT NULL,
    PRIMARY KEY (card_id, position)
);

-- Written in the same transaction as the reward, which also takes the card. A claim names
-- its account, character and card by id, with no foreign key, so that what was given stays
-- on record when they are gone. A card gives its reward once.
CREATE TABLE character_bingo_claims (
    claim_id               BIGINT      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    account_id             BIGINT      NOT NULL,
    character_id           BIGINT      NOT NULL,
    card_id                BIGINT      NOT NULL CONSTRAINT one_claim_per_card UNIQUE,
    card_def_id            BIGINT      NOT NULL CHECK (card_def_id BETWEEN 1 AND 4294967295),
    reward_kind            SMALLINT    NOT NULL CHECK (reward_kind IN (1, 2, 3)),
    reward_item_or_amount  BIGINT      NOT NULL CHECK (reward_item_or_amount BETWEEN 1 AND 4294967295),
    reward_quantity        BIGINT      NOT NULL CHECK (reward_quantity BETWEEN 0 AND 4294967295),
    claimed_at             TIMESTAMPTZ NOT NULL
);

CREATE INDEX character_bingo_claims_by_character ON character_bingo_claims (character_id, claimed_at);
