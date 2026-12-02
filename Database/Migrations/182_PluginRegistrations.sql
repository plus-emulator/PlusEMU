-- What plugins registered: Wired boxes now, furniture interactions and balls later. A row stays while its plugin is off,
-- so the furni stays a Wired box and keeps its settings, until the owner runs "plugins forget <id>".
-- editor_way is 1 for an existing editor, 2 for a described form, 3 for an editor of the plugin's client part.
-- editor_code is the code from the plugin range 20000 to 29999 in the code space of the kind; it never changes while the row exists.
-- Interaction names of plugin boxes have up to 64 characters. Idempotent.

CREATE TABLE IF NOT EXISTS `plugin_registrations` (
  `name` varchar(64) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
  `plugin_id` varchar(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `kind` varchar(16) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  `editor_way` tinyint(3) unsigned NOT NULL DEFAULT 0,
  `editor_code` int(11) NOT NULL DEFAULT 0,
  `definition` mediumtext NOT NULL,
  `first_seen` datetime NOT NULL,
  `last_seen` datetime NOT NULL,
  PRIMARY KEY (`name`),
  KEY `plugin_id` (`plugin_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

ALTER TABLE `furniture` MODIFY `interaction_type` varchar(64) NOT NULL DEFAULT 'default';
