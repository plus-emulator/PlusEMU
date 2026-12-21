-- Stores each user's navigator window, collapsed categories, view modes and saved searches. Idempotent.
CREATE TABLE IF NOT EXISTS `user_navigator_settings` (
  `user_id` int(11) NOT NULL,
  `window_x` int(11) NOT NULL,
  `window_y` int(11) NOT NULL,
  `window_width` int(11) NOT NULL,
  `window_height` int(11) NOT NULL,
  `left_pane_hidden` tinyint(1) NOT NULL DEFAULT 0,
  `results_mode` tinyint(4) NOT NULL DEFAULT 0,
  PRIMARY KEY (`user_id`),
  CONSTRAINT `fk_user_navigator_settings_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_navigator_collapsed_categories` (
  `user_id` int(11) NOT NULL,
  `search_code` varchar(64) NOT NULL,
  PRIMARY KEY (`user_id`, `search_code`),
  CONSTRAINT `fk_user_navigator_collapsed_categories_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_navigator_view_modes` (
  `user_id` int(11) NOT NULL,
  `search_code` varchar(64) NOT NULL,
  `view_mode` tinyint(4) NOT NULL DEFAULT 0,
  PRIMARY KEY (`user_id`, `search_code`),
  CONSTRAINT `fk_user_navigator_view_modes_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_navigator_saved_searches` (
  `id` int(11) unsigned NOT NULL AUTO_INCREMENT,
  `user_id` int(11) NOT NULL,
  `search_code` varchar(64) NOT NULL,
  `filter` varchar(128) NOT NULL DEFAULT '',
  PRIMARY KEY (`id`),
  KEY `user_id` (`user_id`),
  CONSTRAINT `fk_user_navigator_saved_searches_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
