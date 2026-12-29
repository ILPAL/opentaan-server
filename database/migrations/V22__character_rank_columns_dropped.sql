-- The place and score V5 gave each character, which nothing ever changed from what the
-- character started with. The ranking of V21 says both.
--
-- Servers from before V21 read and write these columns: apply this once none of them runs.
--
-- The check of V5 names both columns among others, and PostgreSQL drops a check along with
-- any column it names, so it is made again for the columns that stay.
ALTER TABLE characters
    DROP CONSTRAINT counts_fit_the_client,
    DROP COLUMN rank_placement,
    DROP COLUMN rank_score,
    ADD CONSTRAINT counts_fit_the_client CHECK (
        experience         BETWEEN 0 AND 4294967295
        AND gold           BETWEEN 0 AND 4294967295
        AND league_money   BETWEEN 0 AND 4294967295
        AND soul_points    BETWEEN 0 AND 4294967295
        AND wins           BETWEEN 0 AND 4294967295
        AND losses         BETWEEN 0 AND 4294967295
        AND force_medals   BETWEEN 0 AND 4294967295
        AND kill_medals    BETWEEN 0 AND 4294967295
        AND support_medals BETWEEN 0 AND 4294967295
    );
