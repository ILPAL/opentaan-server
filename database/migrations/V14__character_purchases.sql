-- What each purchase from the shop cost and what it gave, written in the same
-- transaction as the charge and the items.
--
-- V1 made a table for shop transactions in another shape, which nothing ever wrote or
-- read. It is left as it is.
--
-- A purchase names its account and character by id, with no foreign key, so that what
-- was paid stays on record when either is deleted. It is paid in the character's gold
-- or league money, or in its account's cash, and keeps the balance it left.
--
-- A purchase gives the items of its shop row, one or two, in the row's order. An item
-- that lasts a number of days counts them from the purchase.
CREATE TABLE character_purchases (
    purchase_id    BIGINT      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    account_id     BIGINT      NOT NULL,
    character_id   BIGINT      NOT NULL,
    shop_item_id   BIGINT      NOT NULL CHECK (shop_item_id BETWEEN 1 AND 4294967295),
    currency       TEXT        NOT NULL CHECK (currency IN ('gold', 'cash', 'league_money')),
    price          BIGINT      NOT NULL CHECK (price BETWEEN 0 AND 4294967295),
    balance_after  BIGINT      NOT NULL CHECK (balance_after BETWEEN 0 AND 4294967295),
    bought_at      TIMESTAMPTZ NOT NULL
);

CREATE INDEX character_purchases_by_character ON character_purchases (character_id, bought_at);

CREATE TABLE character_purchase_items (
    purchase_id  BIGINT   NOT NULL REFERENCES character_purchases (purchase_id),
    line         SMALLINT NOT NULL CHECK (line IN (0, 1)),
    item_id      BIGINT   NOT NULL CHECK (item_id BETWEEN 1 AND 4294967295),
    quantity     INTEGER  NOT NULL CHECK (quantity BETWEEN 1 AND 65535),
    days         INTEGER  CHECK (days BETWEEN 1 AND 65535),
    PRIMARY KEY (purchase_id, line)
);
