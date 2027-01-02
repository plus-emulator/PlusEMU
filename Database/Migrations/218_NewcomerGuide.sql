-- The guide of a new player: what it says and does on each day, and how far each player is. Idempotent.
-- Day 0 holds what the guide says to a player who comes back during a day. %username% is the name of the player.
-- A line says a text, follows a client link, points an arrow at a part of the screen, or waits for the gift of the step.
CREATE TABLE IF NOT EXISTS `newcomer_guide_lines` (
  `day` int(11) NOT NULL,
  `step` int(11) NOT NULL,
  `position` int(11) NOT NULL,
  `kind` enum('say','link','point','gift') NOT NULL DEFAULT 'say',
  `text` varchar(500) NOT NULL DEFAULT '',
  `pause_seconds` int(11) NOT NULL DEFAULT 4,
  PRIMARY KEY (`day`, `step`, `position`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- The menu of the guide at the end of a step. Without rows the guide goes on by itself.
CREATE TABLE IF NOT EXISTS `newcomer_guide_choices` (
  `day` int(11) NOT NULL,
  `step` int(11) NOT NULL,
  `position` int(11) NOT NULL,
  `kind` enum('proceed','link','tour') NOT NULL DEFAULT 'proceed',
  `label` varchar(100) NOT NULL DEFAULT '',
  `link` varchar(255) NOT NULL DEFAULT '',
  `next_step` int(11) DEFAULT NULL,
  PRIMARY KEY (`day`, `step`, `position`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `user_newcomer_journeys` (
  `user_id` int(11) NOT NULL,
  `day` int(11) NOT NULL DEFAULT 1,
  `step` int(11) NOT NULL DEFAULT 1,
  `line` int(11) NOT NULL DEFAULT 0,
  `opens_on` date NOT NULL,
  `has_guide` tinyint(1) NOT NULL DEFAULT 1,
  `finished` tinyint(1) NOT NULL DEFAULT 0,
  PRIMARY KEY (`user_id`),
  CONSTRAINT `fk_user_newcomer_journeys_user_id` FOREIGN KEY (`user_id`) REFERENCES `users` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES
  ('newcomers.guide_enabled', '1'), ('newcomers.guide_name', 'Frank'), ('newcomers.guide_motto', 'Hotel manager'), ('newcomers.guide_gender', 'M'),
  ('newcomers.guide_look', 'hr-165-45.hd-180-1.ch-4286-62-66.cc-3039-73.lg-285-73.sh-290-1195.ha-4284-73-66.fa-3344-91'), ('newcomers.guide_chat_style', '2'),
  ('newcomers.old_player_gifts', '0');

INSERT IGNORE INTO `newcomer_guide_lines` (`day`, `step`, `position`, `kind`, `text`, `pause_seconds`) VALUES
  (0, 1, 1, 'say', 'Welcome back, %username%!', 4),
  (1, 1, 1, 'say', 'Welcome to Habbo, %username%! - I''m Frank, the Hotel manager. Click on the floor to walk and come on in, this is your home room!', 8),
  (1, 1, 2, 'say', 'Everybody loves ducks.', 5),
  (1, 1, 3, 'say', 'I''ve worked here for YEARS, man.', 4),
  (1, 2, 1, 'gift', '', 0),
  (1, 2, 2, 'say', 'Here''s your first one: a refrigerator that''s always full! You can find it in your inventory.', 5),
  (1, 2, 3, 'point', 'INVENTORY', 1),
  (1, 2, 4, 'say', 'Place your new refrigerator on the floor, then double-click it to get a refreshment.', 6),
  (1, 2, 5, 'say', 'Fridges are for fridge game. NOT for keeping food cold.', 4),
  (1, 3, 1, 'say', 'Bubblejuice is good for you.', 4),
  (1, 4, 1, 'link', 'helpBubble/add/CHAT_INPUT/nux.bot.info.chat.1/BOTTOM_BAR_INVENTORY/nux.bot.info.inventory.1/BOTTOM_BAR_MEMENU/nux.bot.info.memenu.1/BOTTOM_BAR_NAVIGATOR/nux.bot.info.navigator.1/BOTTOM_BAR_CATALOGUE/nux.bot.info.shop.1', 0),
  (1, 5, 1, 'say', 'Tomorrow I''ll be giving you your very own pet - a cat, a dog or a pig!', 6),
  (1, 5, 2, 'say', 'See you tomorrow! Please go explore the hotel on your own', 4),
  (2, 1, 1, 'say', 'Hello, there! It''s great to see you again. Welcome back!', 5),
  (2, 1, 2, 'say', 'Did you know we have pets in Habbo? Oh, yes! Everything from cats and dogs, to crocodiles, bears, frogs, pigs, monkeys and even monster plants!', 7),
  (2, 1, 3, 'say', 'For your gift today, you have three options. Please choose from the menu.', 2),
  (2, 1, 4, 'gift', '', 0),
  (2, 1, 5, 'say', 'Anyone can receive gifts in Habbo.', 4),
  (2, 2, 1, 'say', 'You a member of Habbo Club yet?', 4),
  (2, 2, 2, 'say', 'I have another gift for you today...a Habbo Club membership!', 4),
  (2, 2, 3, 'gift', '', 0),
  (2, 2, 4, 'say', 'For the next 3 days you will have access to Habbo Club and all it''s awesome features - like exclusive clothes and hairstyles!', 7),
  (2, 2, 5, 'say', 'See you tomorrow, %username%!', 4),
  (3, 1, 1, 'say', 'Welcome back, %username%!', 4),
  (3, 1, 2, 'say', 'In Habbo we have a second currency that you earn on your every visit: Duckets! You can use it to buy many things from the <a href=''event:catalog/open/ducket_furni''>duckets section</a> of our shop!', 9),
  (3, 1, 3, 'say', 'Everyone loves receiving presents, right?', 4),
  (3, 1, 4, 'gift', '', 0),
  (3, 1, 5, 'say', 'NEVER. CLICK. SUSPICIOUS. LINKS.', 4),
  (3, 2, 1, 'say', 'Have you enjoyed the Habbo Club? It is the ultimate way to express yourself and stand out from the crowd!', 6),
  (3, 2, 2, 'say', 'For the price of a soda you can join Habbo Club and get thousands of additional clothing, hair and accessory combinations!', 7),
  (3, 2, 3, 'say', 'You can extend your membership <a href=''event:catalog/open/club_buy''>by clicking here.</a>', 5),
  (3, 2, 4, 'say', 'Why don''t you try out a new outfit :)', 4),
  (3, 3, 1, 'say', 'Well, enjoy the rest of your day!', 4),
  (3, 3, 2, 'say', 'Enjoy your stay, %username%!', 4);

INSERT IGNORE INTO `newcomer_guide_choices` (`day`, `step`, `position`, `kind`, `label`, `link`, `next_step`) VALUES
  (1, 1, 1, 'proceed', '${generic.proceed}', '', NULL),
  (1, 1, 2, 'tour', '', '', NULL),
  (1, 2, 1, 'proceed', '${generic.proceed}', '', NULL),
  (1, 3, 1, 'proceed', '${generic.proceed}', '', NULL),
  (2, 1, 1, 'proceed', '${generic.proceed}', '', NULL),
  (3, 1, 1, 'proceed', '${generic.proceed}', '', NULL),
  (3, 2, 1, 'proceed', '${generic.proceed}', '', NULL);
