-- reward_type is the activity point type a quest pays its reward in. -1 pays no currency, just like Habbo.
-- The text step keeps each stored type's value; going straight from the enum to a number would use its list position. Idempotent.
ALTER TABLE `quests` MODIFY COLUMN `reward_type` varchar(11) NOT NULL DEFAULT '0';
UPDATE `quests` SET `reward_type` = '0' WHERE `reward_type` NOT REGEXP '^-?[0-9]+$';
ALTER TABLE `quests` MODIFY COLUMN `reward_type` int(11) NOT NULL DEFAULT 0;
