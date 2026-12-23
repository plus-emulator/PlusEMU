-- Habbo's targeted offers: one special offer at a time, shown in its own window after login. Idempotent.
--
-- targeted_offers is filled by the hotel owner. A user sees the enabled, unexpired offer with the lowest id that they
-- have not bought up and whose catalog offer they could buy from the catalog. Changes count from the next request.
--   identifier        A name for the offer, sent to the client.
--   catalog_offer_id  The catalog_offers row whose products the offer delivers. Its localization_key is the product code.
--   title             Window title. A localization key or plain text.
--   description       Window text. A localization key or plain text.
--   image_url         Window image, relative to the client's image.library.url.
--   icon_url          Bubble icon, relative to the client's image.library.url.
--   price_credits     Credits for one offer. This price replaces the catalog price.
--   price_points      Activity points for one offer.
--   points_type       Activity point type of price_points (0 duckets, 5 diamonds).
--   purchase_limit    How many times each user may buy the offer. One purchase creates at most 100 furni.
--   expires_at        UTC end time. NULL means the offer never ends.
--   enabled           0 hides the offer.
--
-- An offer without a price is not sold. Pets, habbicons, trophies, group furni and badge displays are not sold either, because
-- the offer window cannot ask for their name, text, group or badge. The hotel logs a warning for such a row.
--
-- user_targeted_offers keeps each user's window state and how many they bought.

CREATE TABLE IF NOT EXISTS `targeted_offers` (
  `id` int(11) unsigned NOT NULL AUTO_INCREMENT,
  `identifier` varchar(64) NOT NULL DEFAULT '',
  `catalog_offer_id` int(11) NOT NULL,
  `title` varchar(255) NOT NULL DEFAULT '',
  `description` text NOT NULL,
  `image_url` varchar(255) NOT NULL DEFAULT '',
  `icon_url` varchar(255) NOT NULL DEFAULT '',
  `price_credits` int(11) NOT NULL DEFAULT 0,
  `price_points` int(11) NOT NULL DEFAULT 0,
  `points_type` int(11) NOT NULL DEFAULT 0,
  `purchase_limit` int(11) NOT NULL DEFAULT 1,
  `expires_at` datetime DEFAULT NULL,
  `enabled` tinyint(1) NOT NULL DEFAULT 1,
  PRIMARY KEY (`id`),
  KEY `catalog_offer_id` (`catalog_offer_id`),
  CONSTRAINT `fk_targeted_offers_catalog_offer_id` FOREIGN KEY (`catalog_offer_id`) REFERENCES `catalog_offers` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_targeted_offers` (
  `user_id` int(11) NOT NULL,
  `offer_id` int(11) unsigned NOT NULL,
  `tracking_state` int(11) NOT NULL DEFAULT 0,
  `purchased` int(11) NOT NULL DEFAULT 0,
  PRIMARY KEY (`user_id`,`offer_id`),
  KEY `offer_id` (`offer_id`),
  CONSTRAINT `fk_user_targeted_offers_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE,
  CONSTRAINT `fk_user_targeted_offers_offer_id` FOREIGN KEY (`offer_id`) REFERENCES `targeted_offers` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
