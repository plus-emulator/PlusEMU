-- A timed quest is open while its campaign is live and inside its own offsets from the campaign start.
-- Categories with any time group by the text before a last _<number>, so xmas2012_1 to xmas2012_30 become campaign xmas2012.
-- A category without times stays permanent, except in xmas2012: the list never showed it, so such a day joins and never opens.
-- A group with any unlock or lock gets one campaign: the earliest unlock to the latest lock, where a missing lock means no end.
-- A missing unlock counts from the moment of the migration, so every quest keeps its window from then on.
-- A quest bound equal to the campaign bound is stored as NULL, so moving or prolonging the campaign moves it too.
-- The quest list never showed xmas2012, so its campaign starts disabled. A window that ends before it starts was never live,
-- so its campaign is disabled and open-ended. A taken code gets _quests, then _quests_2 and so on. An offset past 2080 stops at the largest int. Idempotent.

ALTER TABLE `quests`
  ADD COLUMN IF NOT EXISTS `campaign_id` int(11) DEFAULT NULL AFTER `id`,
  ADD COLUMN IF NOT EXISTS `opens_after_seconds` int(11) DEFAULT NULL AFTER `reward_type`,
  ADD COLUMN IF NOT EXISTS `closes_after_seconds` int(11) DEFAULT NULL AFTER `opens_after_seconds`;

CREATE TEMPORARY TABLE `quest_campaign_rows` (
  `quest_id` int(10) unsigned NOT NULL,
  `base` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `unlocks_at` datetime(6) DEFAULT NULL,
  `locks_at` datetime(6) DEFAULT NULL,
  `timed` tinyint(1) NOT NULL,
  PRIMARY KEY (`quest_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

SET @quest_campaign_rows = IF(
  EXISTS(SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'quests' AND COLUMN_NAME = 'timestamp_unlock'),
  'INSERT INTO `quest_campaign_rows` (`quest_id`, `base`, `unlocks_at`, `locks_at`, `timed`)
   SELECT `id`, CONVERT(LEFT(COALESCE(NULLIF(LOWER(REGEXP_REPLACE(REGEXP_REPLACE(`type`, ''_[0-9]+$'', ''''), ''[^A-Za-z0-9_]'', ''_'')), ''''), ''quests''), 57)
          USING ascii) COLLATE ascii_bin,
          `timestamp_unlock`, `timestamp_lock`,
          EXISTS(SELECT 1 FROM `quests` `t` WHERE `t`.`type` = `quests`.`type`
            AND (`t`.`timestamp_unlock` IS NOT NULL OR `t`.`timestamp_lock` IS NOT NULL))
   FROM `quests` WHERE `campaign_id` IS NULL',
  'DO 0'
);
PREPARE quest_campaign_rows_statement FROM @quest_campaign_rows;
EXECUTE quest_campaign_rows_statement;
DEALLOCATE PREPARE quest_campaign_rows_statement;

DELETE FROM `quest_campaign_rows` WHERE `timed` = 0 AND `base` <> 'xmas2012';

SET @quest_campaign_now = UTC_TIMESTAMP();

CREATE TEMPORARY TABLE `quest_campaign_groups` (
  `base` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `starts_at` datetime(6) DEFAULT NULL,
  `ends_at` datetime(6) DEFAULT NULL,
  `enabled` tinyint(1) NOT NULL,
  PRIMARY KEY (`base`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT INTO `quest_campaign_groups` (`base`, `code`, `starts_at`, `ends_at`, `enabled`)
SELECT `base`,
       `base`,
       `starts_at`,
       IF(`ends_at` <= `starts_at`, NULL, `ends_at`),
       `base` <> 'xmas2012' AND NOT IFNULL(`ends_at` <= `starts_at`, 0)
FROM (
  SELECT `base`,
         -- Without any unlock and with one shared end, every quest follows the campaign bounds and the campaign needs no start.
         IF(COUNT(`unlocks_at`) = 0 AND (COUNT(`locks_at`) = 0 OR COUNT(`locks_at`) = COUNT(*) AND MIN(`locks_at`) = MAX(`locks_at`)),
            NULL, MIN(COALESCE(`unlocks_at`, @quest_campaign_now))) AS `starts_at`,
         IF(COUNT(`locks_at`) < COUNT(*), NULL, MAX(`locks_at`)) AS `ends_at`
  FROM `quest_campaign_rows`
  WHERE `timed` = 1
  GROUP BY `base`
  HAVING COUNT(`unlocks_at`) + COUNT(`locks_at`) > 0
) AS `windows`;

-- Without any time in xmas2012 there is no window to take, but the list never showed these quests either.
INSERT IGNORE INTO `quest_campaign_groups` (`base`, `code`, `starts_at`, `ends_at`, `enabled`)
SELECT DISTINCT 'xmas2012', 'xmas2012', NULL, NULL, 0 FROM `quest_campaign_rows` WHERE `base` = 'xmas2012';

CREATE TEMPORARY TABLE `quest_campaign_codes` (
  `base` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PRIMARY KEY (`base`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

DELIMITER //
BEGIN NOT ATOMIC
    DECLARE done BOOL DEFAULT FALSE;
    DECLARE v_base, v_code, v_suffix VARCHAR(64) CHARACTER SET ascii COLLATE ascii_bin;
    DECLARE v_try INT;
    DECLARE quest_groups CURSOR FOR SELECT `base` FROM `quest_campaign_groups` ORDER BY `base`;
    DECLARE CONTINUE HANDLER FOR NOT FOUND SET done = TRUE;

    OPEN quest_groups;

    next_group: LOOP
        FETCH quest_groups INTO v_base;

        IF done THEN
            LEAVE next_group;
        END IF;

        SET v_code = v_base, v_try = 1;

        WHILE EXISTS(SELECT 1 FROM `campaigns` WHERE `code` = v_code)
           OR EXISTS(SELECT 1 FROM `quest_campaign_codes` WHERE `code` = v_code) DO
            SET v_suffix = IF(v_try = 1, '_quests', CONCAT('_quests_', v_try));
            SET v_code = CONCAT(LEFT(v_base, 64 - LENGTH(v_suffix)), v_suffix), v_try = v_try + 1;
        END WHILE;

        INSERT INTO `quest_campaign_codes` (`base`, `code`) VALUES (v_base, v_code);
    END LOOP;

    CLOSE quest_groups;
END //
DELIMITER ;

UPDATE `quest_campaign_groups` g JOIN `quest_campaign_codes` c ON c.`base` = g.`base` SET g.`code` = c.`code`;
DROP TEMPORARY TABLE `quest_campaign_codes`;

START TRANSACTION;

INSERT INTO `campaigns` (`code`, `name`, `owner`, `enabled`, `starts_at`, `ends_at`)
SELECT `code`, `base`, 'hotel', `enabled`, `starts_at`, `ends_at` FROM `quest_campaign_groups`;

UPDATE `quests` q
JOIN `quest_campaign_rows` r ON r.`quest_id` = q.`id`
JOIN `quest_campaign_groups` g ON g.`base` = r.`base`
JOIN `campaigns` c ON c.`code` = g.`code`
SET q.`campaign_id` = c.`id`,
    q.`opens_after_seconds` = IF(r.`unlocks_at` IS NULL OR r.`unlocks_at` <=> g.`starts_at`, NULL,
      LEAST(TIMESTAMPDIFF(SECOND, g.`starts_at`, r.`unlocks_at`), 2147483647)),
    q.`closes_after_seconds` = IF(r.`timed` = 0, 0, IF(r.`locks_at` IS NULL OR r.`locks_at` <=> g.`ends_at`, NULL,
      LEAST(TIMESTAMPDIFF(SECOND, g.`starts_at`, r.`locks_at`), 2147483647)));

COMMIT;

DROP TEMPORARY TABLE `quest_campaign_groups`;
DROP TEMPORARY TABLE `quest_campaign_rows`;

ALTER TABLE `quests`
  ADD KEY IF NOT EXISTS `campaign_id` (`campaign_id`),
  DROP COLUMN IF EXISTS `timestamp_unlock`,
  DROP COLUMN IF EXISTS `timestamp_lock`;
