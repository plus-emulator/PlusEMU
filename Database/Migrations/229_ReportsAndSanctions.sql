-- The words a player hides, the sanctions a player can look up and the reports a player sent. Idempotent.
CREATE TABLE IF NOT EXISTS `user_word_filter` (
  `user_id` int(11) NOT NULL,
  `word` varchar(30) NOT NULL,
  PRIMARY KEY (`user_id`,`word`),
  CONSTRAINT `fk_user_word_filter_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_sanctions` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `user_id` int(11) NOT NULL,
  `kind` enum('ALERT','MUTE','BAN','BAN_PERMANENT','TRADE_LOCK') CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `hours` int(11) NOT NULL DEFAULT 0,
  `reason` varchar(500) NOT NULL DEFAULT '',
  `topic_id` int(11) NOT NULL DEFAULT 0,
  `added_by` varchar(125) NOT NULL DEFAULT '',
  `created_at` datetime NOT NULL,
  `probation_ends_at` datetime NOT NULL,
  PRIMARY KEY (`id`),
  KEY `user_probation` (`user_id`,`probation_ends_at`),
  CONSTRAINT `fk_user_sanctions_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- reported_id is 0 for a report about a room. had_sanction and appeal_had_sanction are empty until staff decide.
CREATE TABLE IF NOT EXISTS `user_reports` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `user_id` int(11) NOT NULL,
  `source` int(11) NOT NULL,
  `topic_id` int(11) NOT NULL DEFAULT 0,
  `reported_id` int(11) NOT NULL DEFAULT 0,
  `reported_name` varchar(125) NOT NULL DEFAULT '',
  `room_id` int(10) unsigned NOT NULL DEFAULT 0,
  `message` varchar(1000) NOT NULL DEFAULT '',
  `evidence` mediumtext NOT NULL DEFAULT '[]',
  `created_at` datetime NOT NULL,
  `decided_at` datetime DEFAULT NULL,
  `had_sanction` tinyint(1) DEFAULT NULL,
  `appealed_at` datetime DEFAULT NULL,
  `appeal_decided_at` datetime DEFAULT NULL,
  `appeal_had_sanction` tinyint(1) DEFAULT NULL,
  PRIMARY KEY (`id`),
  KEY `user_created` (`user_id`,`created_at`),
  CONSTRAINT `fk_user_reports_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES
  ('moderation.sanction.ladder', 'ALERT,MUTE:1,BAN:18,BAN:168,BAN:720,BAN_PERMANENT'),
  ('moderation.sanction.probation_days', '30'),
  ('moderation.report.muted_players', '0'),
  ('moderation.report.appeal_days', '180'),
  ('moderation.info_url', '');

INSERT IGNORE INTO `server_locale` (`key`, `value`) VALUES
  ('moderation.sanction.alert', 'You got alerted for your actions.'),
  ('moderation.sanction.mute', 'You were muted for %hours% hour(s).'),
  ('moderation.sanction.ban', 'You were banned for %hours% hour(s).'),
  ('moderation.sanction.ban_days', 'You were banned for %days% days.'),
  ('moderation.sanction.ban_permanent', 'You were banned permanently.'),
  ('moderation.sanction.trade_lock', 'You could not trade for %days% day(s).'),
  ('moderation.sanction.reason', 'Reason: %reason%'),
  ('moderation.sanction.default_message', 'Please follow the rules of this hotel.'),
  ('moderation.ban.other_account', 'You cannot enter, because your computer or your connection is banned.');

UPDATE `moderation_topic_actions` SET `message_text` = REPLACE(REPLACE(REPLACE(`message_text`, ' via BoonForums.com', ''), 'Habboon.com', 'this hotel'), 'Habboon', 'this hotel')
WHERE `message_text` LIKE '%Boon%';
