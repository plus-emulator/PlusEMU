-- The plans of `plugins purge`, with each thing that a plan removes or keeps and what is done of it. A purge that was stopped halfway goes on with its plan.
-- `acl_permissions.is_kept` marks a permission key of a plugin that is gone, because a part of the hotel still asks for the key.
-- Idempotent.

ALTER TABLE `acl_permissions` ADD COLUMN IF NOT EXISTS `is_kept` tinyint(1) NOT NULL DEFAULT 0 AFTER `is_orphan`;

CREATE TABLE IF NOT EXISTS `plugin_purges` (
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `removal` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL COMMENT 'The number of the uninstall that asked for the purge',
  `install` bigint(20) NOT NULL,
  `state` varchar(16) CHARACTER SET ascii COLLATE ascii_bin NOT NULL COMMENT 'planned, running, done, cancelled or failed',
  `begun` tinyint(1) NOT NULL DEFAULT 0 COMMENT 'Set right before the first delete. From then on the purge runs to its end',
  `code_hash` binary(32) DEFAULT NULL,
  `code_until` datetime(3) DEFAULT NULL,
  `reason_code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT '',
  `reason` text NOT NULL,
  `totals` text NOT NULL COMMENT 'JSON',
  `made_at` datetime NOT NULL,
  `changed_at` datetime NOT NULL,
  PRIMARY KEY (`plugin_id`, `removal`),
  KEY `idx_plugin_purges_state` (`state`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `plugin_purge_items` (
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `removal` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `position` int(11) NOT NULL,
  `kind` varchar(16) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `name` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  `target_id` bigint(20) NOT NULL DEFAULT 0,
  `count` bigint(20) NOT NULL DEFAULT 1,
  `reason_code` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT '' COMMENT 'Why it stays, or empty when it goes',
  `reason` text NOT NULL,
  `uses` text NOT NULL COMMENT 'JSON',
  `removed` bigint(20) NOT NULL DEFAULT 0,
  `done_at` datetime DEFAULT NULL,
  PRIMARY KEY (`plugin_id`, `removal`, `position`),
  CONSTRAINT `fk_plugin_purge_items_purge` FOREIGN KEY (`plugin_id`, `removal`) REFERENCES `plugin_purges` (`plugin_id`, `removal`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
