-- The items each character owns: what it wears, one to a part of its appearance, and
-- the rest, on its items page.
--
-- An item's id is the one the client names it by in every request about it. The
-- database hands them out across every character, so no two items share one, and the
-- client carries 64 bits of it.
--
-- An item is in one of two inventories: the equipment (1), whose positions are the
-- sixteen parts of an appearance, and the items page (2), which has eighty. The client
-- draws an item at the position it is sent without checking it, so none is kept past
-- them. Two items never share a position; the check waits for the end of a statement,
-- so that one statement can swap two of them.
--
-- An item with no expiry never expires. The client counts days in 16 bits from
-- 1 January 1900, so no expiry may reach 6 June 2079, with days to spare for the clock
-- it is shown in.
--
-- The parts a character was created with are not items: they stay in character_parts,
-- and a worn item covers the part in its position for as long as it is worn.
CREATE TABLE character_items (
    item_uid     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    character_id BIGINT      NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    kind         SMALLINT    NOT NULL,
    position     SMALLINT    NOT NULL,
    item_id      BIGINT      NOT NULL,
    quantity     INTEGER     NOT NULL,
    expires_at   TIMESTAMPTZ,
    variant1     INTEGER     NOT NULL,
    variant2     INTEGER     NOT NULL,
    variant3     INTEGER     NOT NULL,
    acquired_at  TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT item_kind_is_kept CHECK (kind IN (1, 2)),
    CONSTRAINT position_fits_the_inventory CHECK (
        (kind = 1 AND position BETWEEN 0 AND 15) OR (kind = 2 AND position BETWEEN 0 AND 79)
    ),
    CONSTRAINT item_fits_the_client CHECK (
        item_id BETWEEN 1 AND 4294967295
        AND quantity BETWEEN 1 AND 65535
        AND variant1 BETWEEN 0 AND 65535
        AND variant2 BETWEEN 0 AND 65535
        AND variant3 BETWEEN 0 AND 65535
    ),
    CONSTRAINT expiry_fits_the_client CHECK (expires_at < TIMESTAMPTZ '2079-06-01 00:00:00+00'),
    CONSTRAINT one_item_per_position UNIQUE (character_id, kind, position) DEFERRABLE INITIALLY IMMEDIATE
);
