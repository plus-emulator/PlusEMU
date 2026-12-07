-- A reward track is live while its campaign is live. Each track gets its own campaign with the track's switch and
-- window, then the track loses its own. The campaign code is the track id in lowercase with other characters as _.
-- A taken code gets _track. A window that ends before it starts was never live, so its campaign is disabled and open-ended. Idempotent.

ALTER TABLE `reward_tracks` ADD COLUMN IF NOT EXISTS `campaign_id` int(11) DEFAULT NULL AFTER `id`;

CREATE TEMPORARY TABLE `reward_track_campaign_codes` (
  `track_id` varchar(64) NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PRIMARY KEY (`track_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT INTO `reward_track_campaign_codes` (`track_id`, `code`)
SELECT `id`, IF(EXISTS(SELECT 1 FROM `campaigns` WHERE `campaigns`.`code` = `base`), CONCAT(LEFT(`base`, 58), '_track'), `base`)
FROM (SELECT `id`, CONVERT(LEFT(LOWER(REGEXP_REPLACE(`id`, '[^A-Za-z0-9_]', '_')), 64) USING ascii) COLLATE ascii_bin AS `base`
      FROM `reward_tracks` WHERE `campaign_id` IS NULL) AS `tracks`;

SET @reward_track_campaigns = IF(
  EXISTS(SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'reward_tracks' AND COLUMN_NAME = 'enabled'),
  'INSERT INTO `campaigns` (`code`, `name`, `owner`, `enabled`, `starts_at`, `ends_at`)
   SELECT m.`code`, t.`id`, ''hotel'',
          t.`enabled` <> 0 AND NOT IFNULL(t.`ends_at` <= t.`starts_at`, 0),
          t.`starts_at`,
          IF(IFNULL(t.`ends_at` <= t.`starts_at`, 0), NULL, t.`ends_at`)
   FROM `reward_tracks` t JOIN `reward_track_campaign_codes` m ON m.`track_id` = t.`id`',
  'SELECT 1'
);
PREPARE reward_track_campaigns_statement FROM @reward_track_campaigns;
EXECUTE reward_track_campaigns_statement;
DEALLOCATE PREPARE reward_track_campaigns_statement;

UPDATE `reward_tracks` t
JOIN `reward_track_campaign_codes` m ON m.`track_id` = t.`id`
JOIN `campaigns` c ON c.`code` = m.`code`
SET t.`campaign_id` = c.`id`;

DROP TEMPORARY TABLE `reward_track_campaign_codes`;

ALTER TABLE `reward_tracks`
  MODIFY `campaign_id` int(11) NOT NULL,
  ADD KEY IF NOT EXISTS `campaign_id` (`campaign_id`),
  DROP COLUMN IF EXISTS `starts_at`,
  DROP COLUMN IF EXISTS `ends_at`,
  DROP COLUMN IF EXISTS `enabled`;
