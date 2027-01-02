-- Helpers: requests for a tour or for help, the chat with the helper, and the helper talent track. Times are UTC. Idempotent.

CREATE TABLE IF NOT EXISTS `helper_cases` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `type` tinyint(4) NOT NULL,
  `requester_id` int(11) NOT NULL,
  `helper_id` int(11) NOT NULL,
  `description` varchar(255) NOT NULL DEFAULT '',
  `asked_at` datetime(6) NOT NULL,
  `started_at` datetime(6) NOT NULL,
  `ended_at` datetime(6) NOT NULL,
  `end_reason` tinyint(4) NOT NULL,
  `helpful` tinyint(1) DEFAULT NULL,
  `reported` tinyint(1) NOT NULL DEFAULT 0,
  `rewarded` tinyint(1) NOT NULL DEFAULT 0,
  PRIMARY KEY (`id`),
  KEY `helper_ended` (`helper_id`, `ended_at`),
  KEY `requester_ended` (`requester_id`, `ended_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE IF NOT EXISTS `helper_messages` (
  `id` int(11) NOT NULL AUTO_INCREMENT,
  `case_id` int(11) NOT NULL,
  `user_id` int(11) NOT NULL,
  `message` varchar(255) NOT NULL,
  `sent_at` datetime(6) NOT NULL,
  PRIMARY KEY (`id`),
  KEY `case_id` (`case_id`),
  CONSTRAINT `fk_helper_messages_case_id` FOREIGN KEY (`case_id`) REFERENCES `helper_cases` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- The reward type is the currency number of the client: -1 credits, 0 duckets, 5 diamonds. Amount 0 pays nothing.
INSERT IGNORE INTO server_settings (`key`, `value`) VALUES
('helpers.enabled', '1'),
('helpers.answer_seconds', '30'),
('helpers.queue_seconds', '300'),
('helpers.request_cooldown_seconds', '60'),
('helpers.reward_type', '0'),
('helpers.reward_amount', '0'),
('helpers.reward_daily_limit', '10');

INSERT IGNORE INTO acl_permissions (`key`, category, description, is_orphan)
VALUES ('helper.tool', 'helper', 'Use the helper tool without the helper talent track.', FALSE);

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'helper.tool' FROM role_permissions WHERE permission_key = 'moderation.tool';

-- Hidden achievements: only their badges and the talent track show them. Tours and duty count in minutes.
INSERT IGNORE INTO achievements (group_name, category, level, progress_needed, visible) VALUES
('ACH_GuideRequester', 'social', 1, 1, 0),
('ACH_GuideRequester', 'social', 2, 5, 0),
('ACH_GuideFeedbackGiver', 'social', 1, 1, 0),
('ACH_GuideFeedbackGiver', 'social', 2, 5, 0),
('ACH_GuideTourTaker', 'social', 1, 1, 0),
('ACH_GuideTourTaker', 'social', 2, 10, 0),
('ACH_GuideTourTaker', 'social', 3, 30, 0),
('ACH_GuideRequestHandler', 'social', 1, 1, 0),
('ACH_GuideRequestHandler', 'social', 2, 5, 0),
('ACH_GuideRequestHandler', 'social', 3, 10, 0),
('ACH_GuideRequestHandler', 'social', 4, 20, 0),
('ACH_GuideRequestHandler', 'social', 5, 40, 0),
('ACH_GuideRequestHandler', 'social', 6, 75, 0),
('ACH_GuideRequestHandler', 'social', 7, 125, 0),
('ACH_GuideRequestHandler', 'social', 8, 200, 0),
('ACH_GuideRequestHandler', 'social', 9, 350, 0),
('ACH_GuideRequestHandler', 'social', 10, 500, 0),
('ACH_GuideTourGiver', 'social', 1, 1, 0),
('ACH_GuideTourGiver', 'social', 2, 10, 0),
('ACH_GuideTourGiver', 'social', 3, 30, 0),
('ACH_GuideTourGiver', 'social', 4, 60, 0),
('ACH_GuideTourGiver', 'social', 5, 120, 0),
('ACH_GuideTourGiver', 'social', 6, 240, 0),
('ACH_GuideTourGiver', 'social', 7, 480, 0),
('ACH_GuideTourGiver', 'social', 8, 960, 0),
('ACH_GuideTourGiver', 'social', 9, 1920, 0),
('ACH_GuideRecommendation', 'social', 1, 1, 0),
('ACH_GuideRecommendation', 'social', 2, 5, 0),
('ACH_GuideRecommendation', 'social', 3, 10, 0),
('ACH_GuideRecommendation', 'social', 4, 25, 0),
('ACH_GuideRecommendation', 'social', 5, 50, 0),
('ACH_GuideRecommendation', 'social', 6, 100, 0),
('ACH_GuideRecommendation', 'social', 7, 200, 0),
('ACH_GuideOnDutyPresence', 'social', 1, 30, 0),
('ACH_GuideOnDutyPresence', 'social', 2, 60, 0),
('ACH_GuideOnDutyPresence', 'social', 3, 120, 0),
('ACH_GuideOnDutyPresence', 'social', 4, 300, 0),
('ACH_GuideOnDutyPresence', 'social', 5, 600, 0),
('ACH_GuideOnDutyPresence', 'social', 6, 1200, 0),
('ACH_GuideOnDutyPresence', 'social', 7, 3000, 0),
('ACH_GuideOnDutyPresence', 'social', 8, 6000, 0),
('ACH_GuideOnDutyPresence', 'social', 9, 12000, 0),
('ACH_GuideChatReviewer', 'social', 1, 1, 0),
('ACH_GuideChatReviewer', 'social', 2, 5, 0),
('ACH_GuideChatReviewer', 'social', 3, 10, 0),
('ACH_GuideChatReviewer', 'social', 4, 25, 0),
('ACH_GuideChatReviewer', 'social', 5, 50, 0),
('ACH_GuideChatReviewer', 'social', 6, 100, 0),
('ACH_GuideChatReviewer', 'social', 7, 200, 0),
('ACH_GuideChatReviewer', 'social', 8, 400, 0),
('ACH_GuideChatReviewRequester', 'social', 1, 1, 0),
('ACH_GuideChatReviewRequester', 'social', 2, 5, 0);

INSERT IGNORE INTO talents (type, level, data_actions, data_gifts) VALUES
('helper', 0, '', ''),
('helper', 1, 'VOTE_IN_COMPETITIONS', ''),
('helper', 2, '', ''),
('helper', 3, 'USE_GUIDE_TOOL', ''),
('helper', 4, '', ''),
('helper', 5, 'JUDGE_CHAT_REVIEWS', ''),
('helper', 6, '', ''),
('helper', 7, '', '');

INSERT INTO talents_sub_levels (talent_type, talent_level, sub_level, badge_code, required_progress)
SELECT 'helper', task.talent_level, task.sub_level, task.badge_code, task.required_progress FROM (
  SELECT 0 AS talent_level, 1 AS sub_level, 'ACH_RegistrationDuration1' AS badge_code, 1 AS required_progress
  UNION ALL SELECT 1, 1, 'ACH_RoomEntry1', 5
  UNION ALL SELECT 1, 2, 'ACH_AllTimeHotelPresence1', 30
  UNION ALL SELECT 1, 3, 'ACH_RespectGiven1', 2
  UNION ALL SELECT 2, 1, 'ACH_GuideTourTaker1', 1
  UNION ALL SELECT 2, 2, 'ACH_GuideRequester1', 1
  UNION ALL SELECT 2, 3, 'ACH_GuideFeedbackGiver1', 1
  UNION ALL SELECT 3, 1, 'ACH_HabboWayGraduate1', 1
  UNION ALL SELECT 4, 1, 'ACH_GuideRequestHandler1', 1
  UNION ALL SELECT 4, 2, 'ACH_GuideTourGiver1', 1
  UNION ALL SELECT 5, 1, 'ACH_GuideRequestHandler2', 4
  UNION ALL SELECT 5, 2, 'ACH_GuideRecommendation1', 1
  UNION ALL SELECT 5, 3, 'ACH_GuideOnDutyPresence1', 30
  UNION ALL SELECT 6, 1, 'ACH_GuideChatReviewer1', 1
  UNION ALL SELECT 6, 2, 'ACH_GuideRequestHandler3', 5
  UNION ALL SELECT 7, 1, 'ACH_GuideChatReviewer2', 4
) task WHERE NOT EXISTS (SELECT 1 FROM talents_sub_levels WHERE talent_type = 'helper');
