-- What plugins made in tables of the hotel: which plugin made a row, and which installation of it. A purge deletes only rows that are named here.
-- The emulator writes the record in the same transaction as the row. A row from before this table has no record.
-- Idempotent.

CREATE TABLE IF NOT EXISTS `plugin_records` (
  `kind` varchar(16) CHARACTER SET ascii COLLATE ascii_bin NOT NULL COMMENT 'furniture, catalog_page, catalog_offer or resource',
  `target_id` bigint(20) unsigned NOT NULL,
  `name` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL COMMENT 'The name of the row when it was made',
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `install` bigint(20) NOT NULL COMMENT 'The number of the installation, or 0 for a plugin that the owner uploaded',
  `made_at` datetime NOT NULL,
  PRIMARY KEY (`kind`, `target_id`),
  KEY `idx_plugin_records_plugin` (`plugin_id`, `install`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
