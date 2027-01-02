-- Renting: a space in a room, and furni from the shop. Idempotent.
--
-- rentable_space_terms is filled by the hotel owner. It says what renting a space costs.
--   furniture_id    The space furni these terms belong to.
--   item_id         One placed space, or 0 for every space of this furni. The terms of one space win.
--   cost            The price for one period.
--   points_type     NULL takes credits. A number takes activity points of that type (0 duckets, 5 diamonds).
--   period_seconds  How long one rent lasts.
--   club_level      0 everybody, 1 or 2 only members of Habbo Club.
--   enabled         0 stops new rents. A running rent ends at its own time. The spaces below start at 0.
--
-- catalog_offer_rentals makes a shop offer a rent offer: the price of the offer pays for period_seconds.
--
-- rentable_space_rents holds the running rents, rentable_space_items the furni placed under them, and items_rented the
-- furni that is rented from the shop. The time of a rented furni starts when it is placed for the first time.

CREATE TABLE IF NOT EXISTS `rentable_space_terms` (
  `furniture_id` int(11) unsigned NOT NULL,
  `item_id` int(10) unsigned NOT NULL DEFAULT 0,
  `cost` int(10) unsigned NOT NULL DEFAULT 0,
  `points_type` int(10) unsigned DEFAULT NULL,
  `period_seconds` int(10) unsigned NOT NULL,
  `club_level` tinyint(3) unsigned NOT NULL DEFAULT 0,
  `enabled` tinyint(1) NOT NULL DEFAULT 1,
  PRIMARY KEY (`furniture_id`, `item_id`),
  CONSTRAINT `fk_rentable_space_terms_furniture` FOREIGN KEY (`furniture_id`) REFERENCES `furniture` (`id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_rentable_space_terms` CHECK (`period_seconds` BETWEEN 1 AND 315360000 AND `club_level` <= 2)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `rentable_space_rents` (
  `space_id` int(10) unsigned NOT NULL,
  `renter_id` int(11) NOT NULL,
  `expires_at` datetime NOT NULL,
  PRIMARY KEY (`space_id`),
  UNIQUE KEY `renter_id` (`renter_id`),
  KEY `expires_at` (`expires_at`),
  CONSTRAINT `fk_rentable_space_rents_space` FOREIGN KEY (`space_id`) REFERENCES `items` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_rentable_space_rents_renter` FOREIGN KEY (`renter_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `rentable_space_items` (
  `item_id` int(10) unsigned NOT NULL,
  `space_id` int(10) unsigned NOT NULL,
  PRIMARY KEY (`item_id`),
  KEY `space_id` (`space_id`),
  CONSTRAINT `fk_rentable_space_items_item` FOREIGN KEY (`item_id`) REFERENCES `items` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_rentable_space_items_rent` FOREIGN KEY (`space_id`) REFERENCES `rentable_space_rents` (`space_id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `catalog_offer_rentals` (
  `offer_id` int(11) NOT NULL,
  `period_seconds` int(10) unsigned NOT NULL,
  PRIMARY KEY (`offer_id`),
  CONSTRAINT `fk_catalog_offer_rentals_offer` FOREIGN KEY (`offer_id`) REFERENCES `catalog_offers` (`id`) ON DELETE CASCADE ON UPDATE CASCADE,
  CONSTRAINT `ck_catalog_offer_rentals_period` CHECK (`period_seconds` BETWEEN 1 AND 315360000)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `items_rented` (
  `item_id` int(10) unsigned NOT NULL,
  `period_seconds` int(10) unsigned NOT NULL,
  `expires_at` datetime DEFAULT NULL,
  PRIMARY KEY (`item_id`),
  KEY `expires_at` (`expires_at`),
  CONSTRAINT `fk_items_rented_item` FOREIGN KEY (`item_id`) REFERENCES `items` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

UPDATE `furniture` SET `interaction_type` = 'rentable_space'
WHERE `interaction_type` = 'default'
  AND `item_name` IN ('hblooza_spacerent3x4', 'hblooza_spacerent5x5', 'hblooza_spacerent6x6', 'hblooza_spacerent7x7', 'spacerent_room', 'test_spacerent', 'testing_rentablespace');

INSERT IGNORE INTO `rentable_space_terms` (`furniture_id`, `item_id`, `cost`, `points_type`, `period_seconds`, `enabled`)
SELECT `id`, 0, CASE `item_name` WHEN 'hblooza_spacerent3x4' THEN 10 WHEN 'hblooza_spacerent5x5' THEN 15 WHEN 'hblooza_spacerent6x6' THEN 20 ELSE 25 END, NULL, 86400, 0
FROM `furniture` WHERE `item_name` IN ('hblooza_spacerent3x4', 'hblooza_spacerent5x5', 'hblooza_spacerent6x6', 'hblooza_spacerent7x7');

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES ('rentable_spaces.enabled', '1');
