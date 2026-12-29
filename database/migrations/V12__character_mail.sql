-- One letter belongs to one character. Its id also identifies its gold attachment, if any.
-- The sender's displayed name is kept with the letter even if that character is later deleted.
CREATE TABLE character_mail (
    mail_id             BIGINT GENERATED ALWAYS AS IDENTITY (MAXVALUE 4294967295) PRIMARY KEY,
    owner_id            BIGINT NOT NULL REFERENCES characters (character_id) ON DELETE CASCADE,
    sender_name         TEXT NOT NULL,
    kind                SMALLINT NOT NULL CHECK (kind BETWEEN 10 AND 13),
    title               TEXT NOT NULL CHECK (char_length(title) <= 20),
    body                TEXT NOT NULL CHECK (char_length(body) <= 256),
    sent_at             BIGINT NOT NULL CHECK (sent_at BETWEEN 0 AND 4294967295),
    expires_at          BIGINT CHECK (expires_at BETWEEN 0 AND 4294967295),
    state               SMALLINT NOT NULL DEFAULT 3 CHECK (state BETWEEN 1 AND 3),
    gold                BIGINT CHECK (gold BETWEEN 1 AND 4294967295),
    CONSTRAINT gold_belongs_to_system_mail CHECK ((gold IS NOT NULL) = (kind = 10)),
    CONSTRAINT accepted_mail_has_gold CHECK (state <> 1 OR gold IS NOT NULL)
);

CREATE INDEX character_mail_inbox ON character_mail (owner_id, sent_at DESC, mail_id DESC);
