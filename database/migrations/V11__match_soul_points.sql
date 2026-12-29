-- A paid match records the Soul Points earned by each qualifying character. NULL
-- means the character earned none from this match, including matches kept before
-- individual Soul Point awards existed. A retry can recover the credited recipients
-- even if their soul mate relationship has since ended.
ALTER TABLE match_payments
    ADD COLUMN soul_points_earned BIGINT,
    ADD CONSTRAINT soul_points_are_earned_by_playing CHECK (
        soul_points_earned IS NULL OR (ending = 'played' AND soul_points_earned BETWEEN 1 AND 4294967295)
    );
