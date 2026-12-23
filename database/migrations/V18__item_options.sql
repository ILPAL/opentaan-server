-- The abilities an item was given for itself, such as those of a ring: what each changes
-- and by how much, the two arrays in the same order.
--
-- They are drawn once, when the item is given, and stay with it wherever it is moved. An
-- item without them has none of its own, or was given before they were kept: the game server
-- draws them for such a ring once, when its character is next selected.
ALTER TABLE character_items
    ADD COLUMN option_types  SMALLINT[],
    ADD COLUMN option_values REAL[],
    ADD CONSTRAINT options_fit_the_client CHECK (
        (option_types IS NULL) = (option_values IS NULL)
        AND cardinality(option_types) = cardinality(option_values)
        AND array_position(option_types, NULL) IS NULL
        AND array_position(option_values, NULL) IS NULL
        AND 0 <= ALL (option_types)
        AND 255 >= ALL (option_types)
        -- Not a number sorts above every number, so the second bound refuses it too.
        AND '-Infinity' < ALL (option_values)
        AND 'Infinity' > ALL (option_values)
    );
