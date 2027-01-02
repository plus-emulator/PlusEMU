-- What a purge needs to know which things are its own.
-- `plugin_permission_keys` names the plugin that registered a permission key. A key without a record stays, because nothing says who made it.
-- `plugin_purges.aside` is the name that a purge gives to the folders it deletes, and `plugin_purge_items.is_aside` says that a folder has it.
-- `plugin_records.is_released` marks what a purge of the same id had to keep. A later purge of this id may remove it.
-- Idempotent.

CREATE TABLE IF NOT EXISTS `plugin_permission_keys` (
  `key` varchar(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `first_seen` datetime NOT NULL,
  `last_seen` datetime NOT NULL,
  PRIMARY KEY (`key`),
  KEY `idx_plugin_permission_keys_plugin` (`plugin_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

ALTER TABLE `plugin_purges` ADD COLUMN IF NOT EXISTS `aside` varchar(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT '' AFTER `begun`;

ALTER TABLE `plugin_purge_items` ADD COLUMN IF NOT EXISTS `is_aside` tinyint(1) NOT NULL DEFAULT 0 AFTER `removed`;

ALTER TABLE `plugin_records` ADD COLUMN IF NOT EXISTS `is_released` tinyint(1) NOT NULL DEFAULT 0 AFTER `install`;
