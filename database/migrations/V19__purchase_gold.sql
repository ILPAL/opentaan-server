-- The gold a purchase gave the character that made it, as the shop's rows paid in cash do,
-- with what a necklace adds to it. None for a purchase that gave no gold, or was made
-- before the game server gave any.
ALTER TABLE character_purchases
    ADD COLUMN given_gold BIGINT CHECK (given_gold BETWEEN 1 AND 4294967295);
