-- Some standard texts of report topics were answers to the reporter, but the player who gets the sanction reads them.
-- An empty text shows `moderation.sanction.default_message`. Texts that an owner changed stay.
-- Idempotent.
UPDATE `moderation_topic_actions` SET `message_text` = '' WHERE `message_text` LIKE 'This CFH has been deemed a non-emergency.%';
UPDATE `moderation_topic_actions` SET `message_text` = 'Do not pretend to be a member of staff or claim to have their powers.'
WHERE `message_text` = 'Do not pretend to be a representative of this hotel Hotel or claim to have their powers.';

UPDATE `server_landing` SET `title` = 'Welcome to the hotel!', `text` = 'Visit a room, meet new friends and make a home of your own.'
WHERE `title` = 'Habboon PlusEMU Edit.';
