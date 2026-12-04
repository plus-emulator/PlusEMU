-- Plugin storage. The tables of plugins themselves are named plg_<plugin id>_<name> and the emulator creates them.
-- plugin_storage_state keeps the number of the last event that a plugin's saved player data includes.
-- plugin_once_keys keeps the once-only keys of plugins. key_hash is the SHA-256 of the key; key_text is its start, for the owner.
-- Idempotent.

CREATE TABLE IF NOT EXISTS `plugin_storage_state` (
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `last_event` bigint(20) unsigned NOT NULL DEFAULT 0,
  PRIMARY KEY (`plugin_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `plugin_once_keys` (
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `key_hash` binary(32) NOT NULL,
  `key_text` varchar(191) NOT NULL DEFAULT '',
  `keep_forever` tinyint(1) NOT NULL DEFAULT 0,
  `created_at` datetime NOT NULL,
  PRIMARY KEY (`plugin_id`,`key_hash`),
  KEY `created_at` (`created_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
