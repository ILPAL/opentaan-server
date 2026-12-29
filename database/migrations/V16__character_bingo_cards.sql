-- The bingo cards each character owns, and which card a purchase sold.
--
-- What is on a card, its cells and the lines that complete it, is in the client's own
-- table, which the server reads too, so a card is kept as which of those it is. What it
-- gives once complete is one of the table's rewards, drawn when the card is bought: the
-- client is sent it with the card, so it is kept as it was drawn.
--
-- A reward lasts some days from when it is won, or until a time the table names, which is
-- one with no zone, as the client shows it. It has neither when it never expires.
CREATE TABLE character_bingo_cards (
    card_id                BIGINT   GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    character_id           BIGINT   NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    card_def_id            BIGINT   NOT NULL,
    reward_kind            SMALLINT NOT NULL,
    reward_item_or_amount  BIGINT   NOT NULL,
    reward_weight          BIGINT   NOT NULL,
    reward_quantity        BIGINT   NOT NULL,
    reward_variant1        BIGINT   NOT NULL,
    reward_variant2        BIGINT   NOT NULL,
    reward_variant3        BIGINT   NOT NULL,
    reward_days            INTEGER,
    reward_expires         TIMESTAMP,
    bought_at              TIMESTAMPTZ NOT NULL,
    CONSTRAINT card_fits_the_client CHECK (
        card_id BETWEEN 1 AND 4294967295 AND card_def_id BETWEEN 1 AND 4294967295
    ),
    CONSTRAINT reward_kind_is_known CHECK (reward_kind IN (1, 2, 3)),
    CONSTRAINT reward_fits_the_client CHECK (
        reward_item_or_amount BETWEEN 1 AND 4294967295
        AND reward_weight BETWEEN 1 AND 4294967295
        AND reward_quantity BETWEEN 0 AND 4294967295
        AND reward_variant1 BETWEEN 0 AND 4294967295
        AND reward_variant2 BETWEEN 0 AND 4294967295
        AND reward_variant3 BETWEEN 0 AND 4294967295
        AND reward_days BETWEEN 1 AND 65535
        AND reward_expires >= TIMESTAMP '1900-01-01 00:00:00'
        AND reward_expires < TIMESTAMP '2079-06-06 00:00:00'
    )
);

CREATE INDEX character_bingo_cards_by_character ON character_bingo_cards (character_id, card_id);

-- The bingo card a purchase sold, or none.
ALTER TABLE character_purchases ADD COLUMN bingo_card_def_id BIGINT
    CONSTRAINT bingo_card_fits_the_client CHECK (bingo_card_def_id BETWEEN 1 AND 4294967295);
