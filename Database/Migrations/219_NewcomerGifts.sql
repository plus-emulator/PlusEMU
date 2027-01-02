-- The gifts of the first days of a new player. Idempotent.
-- A player picks one gift of each step. With a menu_text the guide offers the gift in its menu, without one it opens the gift window.
-- The picture is a path in the image library.
CREATE TABLE IF NOT EXISTS `newcomer_gifts` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `day` int(11) NOT NULL,
  `step` int(11) NOT NULL,
  `position` int(11) NOT NULL,
  `picture` varchar(255) NOT NULL DEFAULT '',
  `menu_text` varchar(100) NOT NULL DEFAULT '',
  PRIMARY KEY (`id`),
  UNIQUE KEY `day_step_position` (`day`, `step`, `position`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- What is in a gift. reward is an item_name for furni, "type race colour name" for a pet and a code for a badge. amount is the days for club.
-- The client shows the text behind text_key, or the name of product_code when the key is empty.
CREATE TABLE IF NOT EXISTS `newcomer_gift_products` (
  `gift_id` int(11) NOT NULL,
  `position` int(11) NOT NULL,
  `kind` enum('furni','pet','club','badge') NOT NULL DEFAULT 'furni',
  `product_code` varchar(100) NOT NULL DEFAULT '',
  `text_key` varchar(100) NOT NULL DEFAULT '',
  `reward` varchar(100) NOT NULL DEFAULT '',
  `amount` int(11) NOT NULL DEFAULT 1,
  PRIMARY KEY (`gift_id`, `position`),
  CONSTRAINT `fk_newcomer_gift_products_gift_id` FOREIGN KEY (`gift_id`) REFERENCES `newcomer_gifts` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- One row closes a step for a player. gift_id has no foreign key, so a removed gift keeps the step closed.
CREATE TABLE IF NOT EXISTS `user_newcomer_gifts` (
  `user_id` int(11) NOT NULL,
  `day` int(11) NOT NULL,
  `step` int(11) NOT NULL,
  `gift_id` int(11) NOT NULL,
  `received_at` datetime NOT NULL,
  PRIMARY KEY (`user_id`, `day`, `step`),
  CONSTRAINT `fk_user_newcomer_gifts_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `newcomer_gifts` (`id`, `day`, `step`, `position`, `picture`, `menu_text`) VALUES
  (1, 1, 2, 1, 'hof_furni/icons/fridge_icon.png', ''),
  (2, 2, 1, 1, 'catalogue/pet_cat.png', '${avatar.widget.nux.get.gift.d2s1g1}'),
  (3, 2, 1, 2, 'catalogue/pet_dog.png', '${avatar.widget.nux.get.gift.d2s1g2}'),
  (4, 2, 1, 3, 'catalogue/pet_pig.png', '${avatar.widget.nux.get.gift.d2s1g3}'),
  (5, 2, 2, 1, 'catalogue/hc_teaser.gif', ''),
  (6, 3, 1, 1, 'hof_furni/icons/tv_luxus_icon.png', ''),
  (7, 3, 1, 2, 'hof_furni/icons/sofa_silo_icon.png', ''),
  (8, 3, 1, 3, 'hof_furni/icons/duck_icon.png', '');

INSERT IGNORE INTO `newcomer_gift_products` (`gift_id`, `position`, `kind`, `product_code`, `text_key`, `reward`, `amount`) VALUES
  (1, 1, 'furni', 'fridge', '', 'fridge', 1),
  (2, 1, 'pet', '', 'nux.gift.cat', '1 0 FFFFFF Whiskers', 1),
  (3, 1, 'pet', '', 'nux.gift.dog', '0 0 FFFFFF Buddy', 1),
  (4, 1, 'pet', '', 'nux.gift.pig', '5 0 FFFFFF Truffle', 1),
  (5, 1, 'club', '', 'tooltip.habboclub', '', 3),
  (6, 1, 'furni', 'tv_luxus', '', 'tv_luxus', 1),
  (7, 1, 'furni', 'sofa_silo', '', 'sofa_silo', 1),
  (8, 1, 'furni', 'duck', '', 'duck', 1);
