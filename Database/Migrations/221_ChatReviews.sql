-- Chat reviews: guardians judge the chat of a reported player. Times are UTC. Idempotent.

CREATE TABLE IF NOT EXISTS `chat_reviews` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `reporter_id` int(11) NOT NULL,
  `suspect_id` int(11) NOT NULL,
  `room_id` int(10) unsigned NOT NULL,
  `record` text NOT NULL,
  `reported_at` datetime(6) NOT NULL,
  `closed_at` datetime(6) NOT NULL,
  `verdict` tinyint(4) DEFAULT NULL COMMENT '0 acceptable, 1 bad, 2 very bad, NULL no answer',
  PRIMARY KEY (`id`),
  KEY `reporter_closed` (`reporter_id`, `closed_at`),
  KEY `suspect_closed` (`suspect_id`, `closed_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `chat_review_votes` (
  `review_id` int(11) NOT NULL,
  `guardian_id` int(11) NOT NULL,
  `vote` tinyint(4) DEFAULT NULL COMMENT '0 acceptable, 1 bad, 2 very bad, NULL no vote',
  PRIMARY KEY (`review_id`, `guardian_id`),
  KEY `guardian_id` (`guardian_id`),
  CONSTRAINT `fk_chat_review_votes_review_id` FOREIGN KEY (`review_id`) REFERENCES `chat_reviews` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Mute minutes 0: no mute by the vote, the moderators decide.
INSERT IGNORE INTO server_settings (`key`, `value`) VALUES
('chat_reviews.enabled', '1'),
('chat_reviews.guardians', '5'),
('chat_reviews.votes_needed', '3'),
('chat_reviews.answer_seconds', '30'),
('chat_reviews.voting_seconds', '120'),
('chat_reviews.record_minutes', '15'),
('chat_reviews.record_lines', '50'),
('chat_reviews.report_cooldown_seconds', '300'),
('chat_reviews.invalid_reports', '3'),
('chat_reviews.invalid_reports_hours', '24'),
('chat_reviews.mute_minutes_bad', '0'),
('chat_reviews.mute_minutes_very_bad', '0');

INSERT IGNORE INTO acl_permissions (`key`, category, description, is_orphan)
VALUES ('helper.chat_reviews', 'helper', 'Review chats as a guardian without the helper talent track.', FALSE);

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'helper.chat_reviews' FROM role_permissions WHERE permission_key = 'moderation.tool';
