-- Each character's bingo inventory (3): the bingo materials it owns, such as the gems a
-- purchase from the shop gives with an item.
--
-- The client lists a bingo inventory's items in the order it is sent them and keeps no
-- places for them, so a position only has to fit in the byte it is sent in. The client
-- never looks for expired items in a bingo inventory, so none of them expires.
ALTER TABLE character_items DROP CONSTRAINT item_kind_is_kept;
ALTER TABLE character_items ADD CONSTRAINT item_kind_is_kept CHECK (kind IN (1, 2, 3));

ALTER TABLE character_items DROP CONSTRAINT position_fits_the_inventory;
ALTER TABLE character_items ADD CONSTRAINT position_fits_the_inventory CHECK (
    (kind = 1 AND position BETWEEN 0 AND 15)
    OR (kind = 2 AND position BETWEEN 0 AND 79)
    OR (kind = 3 AND position BETWEEN 0 AND 255)
);

ALTER TABLE character_items ADD CONSTRAINT bingo_items_never_expire CHECK (kind <> 3 OR expires_at IS NULL);
