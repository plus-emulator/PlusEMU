-- One schedule for every limited-time campaign. Times are UTC. Idempotent.

CREATE TABLE IF NOT EXISTS `campaigns` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `name` varchar(100) NOT NULL DEFAULT '',
  `owner` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT 'hotel',
  `enabled` tinyint(1) NOT NULL DEFAULT 0,
  `starts_at` datetime(6) DEFAULT NULL,
  `ends_at` datetime(6) DEFAULT NULL,
  `promo_title` varchar(100) NOT NULL DEFAULT '',
  `promo_image` varchar(255) NOT NULL DEFAULT '',
  `promo_link` varchar(255) NOT NULL DEFAULT '',
  `revision` int(11) NOT NULL DEFAULT 1,
  `updated_by` int(11) DEFAULT NULL,
  `updated_at` datetime(6) NOT NULL DEFAULT UTC_TIMESTAMP(6),
  PRIMARY KEY (`id`),
  UNIQUE KEY `code` (`code`),
  CONSTRAINT `campaign_window` CHECK (`starts_at` IS NULL OR `ends_at` IS NULL OR `ends_at` > `starts_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `campaign_audit` (
  `id` bigint(20) NOT NULL AUTO_INCREMENT,
  `campaign_id` int(11) NOT NULL,
  `user_id` int(11) DEFAULT NULL,
  `action` varchar(32) NOT NULL,
  `revision` int(11) NOT NULL,
  `summary` varchar(500) NOT NULL DEFAULT '',
  `at` datetime(6) NOT NULL,
  PRIMARY KEY (`id`),
  KEY `campaign` (`campaign_id`, `id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO acl_permissions (`key`, category, description, is_orphan)
VALUES ('command.update_campaigns', 'command', 'Reload the campaign schedule.', FALSE);

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'command.update_campaigns' FROM role_permissions WHERE permission_key = 'command.update_quests';
