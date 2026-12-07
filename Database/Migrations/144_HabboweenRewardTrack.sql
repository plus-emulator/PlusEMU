-- Habbo's Habboween 2026 reward track. Its prizes give Letters (activity point type 104) to spend on the hween26sc catalog page.
-- Prizes use Habbo's product format: product_item_type_id picks the product and reward_type holds its id, code or currency type.
-- From migration 187 on a track has no window of its own, so it gets a campaign with its own code.
SET @habboween_campaign = IF(
  EXISTS(SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'reward_tracks' AND COLUMN_NAME = 'campaign_id'),
  'INSERT IGNORE INTO campaigns (code, name, enabled) VALUES (''habboween2026'', ''habboween2026'', 1)',
  'SELECT 1'
);
PREPARE habboween_campaign_statement FROM @habboween_campaign;
EXECUTE habboween_campaign_statement;
DEALLOCATE PREPARE habboween_campaign_statement;

SET @habboween_track = IF(
  EXISTS(SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'reward_tracks' AND COLUMN_NAME = 'campaign_id'),
  'INSERT IGNORE INTO reward_tracks (id, campaign_id, theme, sort_order, has_premium, premium_task_points_boost, premium_instant_points, premium_cost_diamonds, premium_cost_credits)
   SELECT ''habboween2026'', id, ''red'', 1, 1, 1.2, 0, 75, 75 FROM campaigns WHERE code = ''habboween2026''',
  'INSERT IGNORE INTO reward_tracks (id, theme, sort_order, starts_at, ends_at, has_premium, premium_task_points_boost, premium_instant_points, premium_cost_diamonds, premium_cost_credits, enabled)
   VALUES (''habboween2026'', ''red'', 1, NULL, NULL, 1, 1.2, 0, 75, 75, 1)'
);
PREPARE habboween_track_statement FROM @habboween_track;
EXECUTE habboween_track_statement;
DEALLOCATE PREPARE habboween_track_statement;

INSERT IGNORE INTO reward_track_tasks (track_id, id, action_type, parameter, premium, sort_order) VALUES
    ('habboween2026', 'start_campaign', 'custom_wired_action', '', 0, 1),
    ('habboween2026', 'game1', 'custom_wired_action', '', 0, 2),
    ('habboween2026', 'game2', 'custom_wired_action', '', 0, 3),
    ('habboween2026', 'game3', 'custom_wired_action', '', 0, 4),
    ('habboween2026', 'game4', 'custom_wired_action', '', 0, 5),
    ('habboween2026', 'finish_campaign', 'custom_wired_action', '', 0, 6),
    ('habboween2026', 'find_frogs', 'custom_wired_action', '', 0, 7),
    ('habboween2026', 'grow_plants', 'custom_wired_action', '', 0, 8),
    ('habboween2026', 'greenhouse', 'custom_wired_action', '', 0, 9),
    ('habboween2026', 'scratch_pets', 'pet_respect', '', 0, 10),
    ('habboween2026', 'feed_pets', 'pet_eat', '', 0, 11),
    ('habboween2026', 'level_pets', 'pet_level', '', 0, 12),
    ('habboween2026', 'pet_visit', 'pet_other_users_room', '', 0, 13),
    ('habboween2026', 'hween_outfit', 'change_figure', '', 0, 14),
    ('habboween2026', 'plant_mnstr', 'plant_monster_plant', '', 0, 15),
    ('habboween2026', 'treat_mnstr', 'treat_monster_plant', '', 0, 16),
    ('habboween2026', 'breed_mnstr', 'breed_monster_plant', '', 0, 17);

INSERT IGNORE INTO reward_track_task_levels (track_id, task_id, level, required_count, points_reward, premium) VALUES
    ('habboween2026', 'start_campaign', 1, 1, 100, 0),
    ('habboween2026', 'game1', 1, 1, 100, 0),
    ('habboween2026', 'game2', 1, 1, 100, 0),
    ('habboween2026', 'game3', 1, 1, 100, 0),
    ('habboween2026', 'game4', 1, 1, 100, 0),
    ('habboween2026', 'finish_campaign', 1, 1, 200, 0),
    ('habboween2026', 'find_frogs', 1, 1, 10, 0),
    ('habboween2026', 'find_frogs', 2, 10, 20, 0),
    ('habboween2026', 'find_frogs', 3, 25, 30, 0),
    ('habboween2026', 'find_frogs', 4, 40, 40, 0),
    ('habboween2026', 'find_frogs', 5, 50, 50, 0),
    ('habboween2026', 'grow_plants', 1, 1, 10, 0),
    ('habboween2026', 'grow_plants', 2, 6, 40, 0),
    ('habboween2026', 'greenhouse', 1, 1, 100, 0),
    ('habboween2026', 'scratch_pets', 1, 3, 10, 0),
    ('habboween2026', 'scratch_pets', 2, 9, 30, 0),
    ('habboween2026', 'scratch_pets', 3, 18, 50, 0),
    ('habboween2026', 'scratch_pets', 4, 30, 100, 0),
    ('habboween2026', 'feed_pets', 1, 1, 10, 0),
    ('habboween2026', 'feed_pets', 2, 5, 30, 0),
    ('habboween2026', 'feed_pets', 3, 10, 50, 0),
    ('habboween2026', 'feed_pets', 4, 20, 100, 0),
    ('habboween2026', 'level_pets', 1, 1, 10, 0),
    ('habboween2026', 'level_pets', 2, 3, 30, 0),
    ('habboween2026', 'level_pets', 3, 5, 50, 0),
    ('habboween2026', 'level_pets', 4, 10, 100, 0),
    ('habboween2026', 'pet_visit', 1, 1, 20, 0),
    ('habboween2026', 'hween_outfit', 1, 1, 30, 0),
    ('habboween2026', 'plant_mnstr', 1, 1, 30, 0),
    ('habboween2026', 'treat_mnstr', 1, 1, 50, 0),
    ('habboween2026', 'breed_mnstr', 1, 1, 100, 0);

INSERT IGNORE INTO reward_track_prizes (track_id, id, required_points, product_item_type_id, reward_type, extra_params, reward_amount, premium, sort_order) VALUES
    ('habboween2026', 'free1', 100, 12, '72', '', 1, 0, 1),
    ('habboween2026', 'premium1', 100, 8, '0', '', 250, 1, 2),
    ('habboween2026', 'free2', 150, 8, '104', '', 100, 0, 3),
    ('habboween2026', 'premium2', 150, 8, '104', '', 100, 1, 4),
    ('habboween2026', 'free3', 200, 12, '73', '', 1, 0, 5),
    ('habboween2026', 'premium3', 200, 1, '4582', '', 1, 1, 6),
    ('habboween2026', 'free4', 250, 8, '104', '', 100, 0, 7),
    ('habboween2026', 'premium4', 250, 8, '104', '', 100, 1, 8),
    ('habboween2026', 'free5', 300, 1, '14388', '', 1, 0, 9),
    ('habboween2026', 'premium5', 300, 1, '19144', '', 1, 1, 10),
    ('habboween2026', 'free6', 350, 1, '19112', '', 1, 0, 11),
    ('habboween2026', 'premium6', 350, 1, '4593', '', 3, 1, 12),
    ('habboween2026', 'free7', 400, 8, '104', '', 100, 0, 13),
    ('habboween2026', 'premium7', 400, 8, '104', '', 100, 1, 14),
    ('habboween2026', 'free8', 450, 12, '74', '', 1, 0, 15),
    ('habboween2026', 'premium8', 450, 1, '19120', '', 1, 1, 16),
    ('habboween2026', 'free9', 500, 8, '104', '', 100, 0, 17),
    ('habboween2026', 'premium9', 500, 8, '104', '', 100, 1, 18),
    ('habboween2026', 'free10', 550, 12, '75', '', 1, 0, 19),
    ('habboween2026', 'premium10', 550, 8, '5', '', 10, 1, 20),
    ('habboween2026', 'free11', 600, 1, '19129', '', 1, 0, 21),
    ('habboween2026', 'premium11', 600, 8, '0', '', 250, 1, 22),
    ('habboween2026', 'free12', 650, 8, '104', '', 100, 0, 23),
    ('habboween2026', 'premium12', 650, 8, '104', '', 100, 1, 24),
    ('habboween2026', 'free13', 700, 12, '76', '', 1, 0, 25),
    ('habboween2026', 'premium13', 700, 1, '19128', '', 1, 1, 26),
    ('habboween2026', 'free14', 750, 1, '14388', '', 1, 0, 27),
    ('habboween2026', 'premium14', 750, 8, '7', '', 10, 1, 28),
    ('habboween2026', 'free15', 800, 8, '104', '', 100, 0, 29),
    ('habboween2026', 'premium15', 800, 8, '104', '', 100, 1, 30),
    ('habboween2026', 'free16', 850, 12, '77', '', 1, 0, 31),
    ('habboween2026', 'premium16', 850, 8, '0', '', 300, 1, 32),
    ('habboween2026', 'free17', 900, 1, '19110', '', 1, 0, 33),
    ('habboween2026', 'premium17', 900, 1, '4578', '', 1, 1, 34),
    ('habboween2026', 'free18', 950, 8, '104', '', 100, 0, 35),
    ('habboween2026', 'premium18', 950, 8, '104', '', 100, 1, 36),
    ('habboween2026', 'free19', 1000, 12, '78', '', 1, 0, 37),
    ('habboween2026', 'premium19', 1000, 6, 'GENERIC', 'hr-3020-34.hd-3091-2.ch-225-92.lg-3058-100.sh-3089-1338.ca-3084-78-108.wa-2005', 1, 1, 38),
    ('habboween2026', 'free20', 1050, 8, '104', '', 100, 0, 39),
    ('habboween2026', 'premium20', 1050, 8, '104', '', 100, 1, 40),
    ('habboween2026', 'free21', 1100, 12, '79', '', 1, 0, 41),
    ('habboween2026', 'premium21', 1100, 8, '0', '', 400, 1, 42),
    ('habboween2026', 'free22', 1150, 8, '104', '', 150, 0, 43),
    ('habboween2026', 'premium22', 1150, 8, '104', '', 150, 1, 44),
    ('habboween2026', 'free23', 1200, 1, '19141', '', 1, 0, 45),
    ('habboween2026', 'premium23', 1200, 1, '19412', '', 1, 1, 46),
    ('habboween2026', 'free24', 1250, 8, '104', '', 150, 0, 47),
    ('habboween2026', 'premium24', 1250, 8, '104', '', 150, 1, 48),
    ('habboween2026', 'free25', 1300, 12, '80', '', 1, 0, 49),
    ('habboween2026', 'premium25', 1300, 8, '7', '', 25, 1, 50),
    ('habboween2026', 'free26', 1350, 8, '104', '', 200, 0, 51),
    ('habboween2026', 'premium26', 1350, 8, '104', '', 200, 1, 52),
    ('habboween2026', 'free27', 1400, 1, '19109', '', 1, 0, 53),
    ('habboween2026', 'premium27', 1400, 1, '2131', '', 5, 1, 54),
    ('habboween2026', 'free28', 1450, 8, '104', '', 200, 0, 55),
    ('habboween2026', 'premium28', 1450, 8, '104', '', 200, 1, 56),
    ('habboween2026', 'free29', 1500, 12, '81', '', 1, 0, 57),
    ('habboween2026', 'premium29', 1500, 8, '5', '', 25, 1, 58),
    ('habboween2026', 'free30', 1650, 4, 'DAD18', '', 1, 0, 59),
    ('habboween2026', 'premium30', 1650, 4, 'DAD19', '', 1, 1, 60);
