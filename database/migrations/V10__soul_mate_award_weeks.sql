-- Store the UTC Monday that owns the running weekly counter. The total is
-- independent of the week and never resets. An undated imported counter starts
-- in the week in which this migration first gives it a date.
ALTER TABLE character_soul_mates
    ADD COLUMN weekly_points_week DATE,
    ADD CONSTRAINT soul_mate_point_week_starts_on_monday
        CHECK (EXTRACT(ISODOW FROM weekly_points_week) = 1);

UPDATE character_soul_mates
SET weekly_points_week = date_trunc('week', CURRENT_TIMESTAMP AT TIME ZONE 'UTC')::date
WHERE weekly_points <> 0;
