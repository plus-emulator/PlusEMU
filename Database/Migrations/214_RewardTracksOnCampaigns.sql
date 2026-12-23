-- A reward track is live while its campaign is live. Each track gets its own campaign with the track's switch and
-- window, then the track loses its own. The campaign code is the track id in lowercase with other characters as _.
-- A taken code gets _track, then _track_2, _track_3 and so on. A window that ends before it starts was never live, so its campaign is disabled and open-ended. Idempotent.

ALTER TABLE `reward_tracks` ADD COLUMN IF NOT EXISTS `campaign_id` int(11) DEFAULT NULL AFTER `id`;

CREATE TEMPORARY TABLE `reward_track_campaign_codes` (
  `track_id` varchar(64) NOT NULL,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  PRIMARY KEY (`track_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

DELIMITER //
BEGIN NOT ATOMIC
    DECLARE done BOOL DEFAULT FALSE;
    DECLARE v_track VARCHAR(64);
    DECLARE v_base, v_code, v_suffix VARCHAR(64) CHARACTER SET ascii COLLATE ascii_bin;
    DECLARE v_try INT;
    DECLARE tracks CURSOR FOR
        SELECT `id`, CONVERT(LEFT(LOWER(REGEXP_REPLACE(`id`, '[^A-Za-z0-9_]', '_')), 64) USING ascii) COLLATE ascii_bin
        FROM `reward_tracks` WHERE `campaign_id` IS NULL ORDER BY `id` COLLATE utf8mb4_bin;
    DECLARE CONTINUE HANDLER FOR NOT FOUND SET done = TRUE;

    OPEN tracks;

    next_track: LOOP
        FETCH tracks INTO v_track, v_base;

        IF done THEN
            LEAVE next_track;
        END IF;

        SET v_code = v_base, v_try = 1;

        WHILE EXISTS(SELECT 1 FROM `campaigns` WHERE `code` = v_code)
           OR EXISTS(SELECT 1 FROM `reward_track_campaign_codes` WHERE `code` = v_code) DO
            SET v_suffix = IF(v_try = 1, '_track', CONCAT('_track_', v_try));
            SET v_code = CONCAT(LEFT(v_base, 64 - LENGTH(v_suffix)), v_suffix), v_try = v_try + 1;
        END WHILE;

        INSERT INTO `reward_track_campaign_codes` (`track_id`, `code`) VALUES (v_track, v_code);
    END LOOP;

    CLOSE tracks;
END //
DELIMITER ;

START TRANSACTION;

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

COMMIT;

DROP TEMPORARY TABLE `reward_track_campaign_codes`;

ALTER TABLE `reward_tracks`
  MODIFY `campaign_id` int(11) NOT NULL,
  ADD KEY IF NOT EXISTS `campaign_id` (`campaign_id`),
  DROP COLUMN IF EXISTS `starts_at`,
  DROP COLUMN IF EXISTS `ends_at`,
  DROP COLUMN IF EXISTS `enabled`;
