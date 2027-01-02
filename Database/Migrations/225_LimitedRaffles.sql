-- Limited furni that is announced with a countdown and raffled. Idempotent.
--
-- catalog_offer_limited gets
--   released_at     When the offer comes into the shop (UTC). NULL sells it at once, to whoever is first.
--   raffle_seconds  How long the raffle stays open after the release. NULL takes the hotel setting
--                   catalog.limited.raffle_seconds, 0 sells to whoever is first.
--   drawn_at        Set by the hotel when the raffle was drawn. Serials that are left are sold to whoever is first.
--
-- catalog_raffle_entries holds who paid for a raffle and what happens with it. A row goes away in the same step that
-- hands over the furni or gives the money back.

ALTER TABLE `catalog_offer_limited`
  ADD COLUMN IF NOT EXISTS `released_at` datetime DEFAULT NULL,
  ADD COLUMN IF NOT EXISTS `raffle_seconds` int(10) unsigned DEFAULT NULL,
  ADD COLUMN IF NOT EXISTS `drawn_at` datetime DEFAULT NULL;

-- No foreign key on the offer: when a shop update drops it, the players still get their money back.
CREATE TABLE IF NOT EXISTS `catalog_raffle_entries` (
  `offer_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  `furniture_id` int(11) unsigned NOT NULL,
  `extra_data` text NOT NULL,
  `credits` int(10) unsigned NOT NULL,
  `points` int(10) unsigned NOT NULL,
  `points_type` int(10) unsigned NOT NULL,
  `entered_at` datetime NOT NULL,
  `state` enum('entered','won','lost','cancelled') NOT NULL DEFAULT 'entered',
  `serial` int(10) unsigned NOT NULL DEFAULT 0,
  `series` int(10) unsigned NOT NULL DEFAULT 0,
  PRIMARY KEY (`offer_id`, `user_id`),
  KEY `user_id` (`user_id`),
  CONSTRAINT `fk_catalog_raffle_entries_user` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES
  ('catalog.limited.raffle_seconds', '60'),
  ('catalog.limited.announced_hours', '24');
