-- Habbo's cinematic wired furni, the user effect boxes, Play Trax Sound, Trax packs 80 and 81 and the Camera Disabler, with Habbo's
-- furnidata. They get no offer.
-- A hotel that already has the classname, or a furnidata row on the same sprite id, keeps its own row.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

CREATE TEMPORARY TABLE cinematic_201 (
    item_name VARCHAR(70) NOT NULL PRIMARY KEY,
    sprite_id INT NOT NULL,
    name VARCHAR(56) NOT NULL,
    description VARCHAR(120) NOT NULL,
    interaction VARCHAR(25) NOT NULL,
    custom_params VARCHAR(16) NOT NULL,
    special_type INT NOT NULL,
    can_stand_on TINYINT NOT NULL,
    height DOUBLE NOT NULL,
    category VARCHAR(16) NOT NULL,
    furni_line VARCHAR(16) NOT NULL
) ENGINE=MEMORY;
INSERT INTO cinematic_201 (item_name, sprite_id, name, description, interaction, custom_params, special_type, can_stand_on, height, category,
    furni_line) VALUES
    ('sound_set_80', 19655, 'Video Game Sounds, Vol. 1', '', 'default', '80', 7, 0, 0.2, 'music', 'traxpax'),
    ('sound_set_81', 19656, 'Video Game Sounds, Vol. 2', '', 'default', '81', 7, 0, 0.2, 'music', 'traxpax'),
    ('wf_act_cine_camera_fx', 19657, 'WIRED Effect: Camera FX', 'wf_act_cine_camera_fx desc', 'wired_effect', '75', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_camera_shake', 19658, 'WIRED Effect: Camera Shake', 'wf_act_cine_camera_shake desc', 'wired_effect', '71', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_close_speech', 19659, 'WIRED Effect: Close Cinematic Speech', 'wf_act_cine_close_speech desc', 'wired_effect', '86', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_control_camera', 19660, 'WIRED Effect: Control User Camera', 'wf_act_cine_control_camera desc', 'wired_effect', '76', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_darkness', 19661, 'WIRED Effect: Darkness & Spotlight', 'wf_act_cine_darkness desc', 'wired_effect', '79', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_follow_object', 19662, 'WIRED Effect: Camera Follows Object', 'wf_act_cine_follow_object desc', 'wired_effect', '73', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_move_camera', 19663, 'WIRED Effect: Move Camera to Location', 'wf_act_cine_move_camera desc', 'wired_effect', '72', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_speech', 19664, 'WIRED Effect: Cinematic Speech', 'wf_act_cine_speech desc', 'wired_effect', '80', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_stop_camera', 19665, 'WIRED Effect: Stop Camera Control', 'wf_act_cine_stop_camera desc', 'wired_effect', '70', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_cine_zoom_camera', 19666, 'WIRED Effect: Zoom Camera', 'wf_act_cine_zoom_camera desc', 'wired_effect', '74', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_give_user_effect', 19668, 'WIRED Effect: Give User Effect', 'wf_act_give_user_effect desc', 'wired_effect', '83', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_give_user_effect_sandbox', 19669, 'WIRED Effect: Give User Effect (sandbox)', 'wf_act_give_user_effect_sandbox desc', 'wired_effect', '84', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_move_furni_towards', 19671, 'WIRED Effect: Move Furni Towards', 'wf_act_move_furni_towards desc', 'wired_effect', '81', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_play_trax_sound', 19674, 'WIRED Effect: Play Trax Sound', 'wf_act_play_trax_sound desc', 'wired_effect', '85', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_set_speech_visibility', 19676, 'WIRED Effect: Set Speech Visibility', 'wf_act_set_speech_visibility desc', 'wired_effect', '82', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_act_user_walk_to_furni', 19677, 'WIRED Effect: User walks to Furni', 'wf_act_user_walk_to_furni desc', 'wired_effect', '78', 1, 0, 0.65, 'wired', 'wired'),
    ('wf_cnd_cine_camera_controlled', 19678, 'WIRED Condition: Camera is Controlled', 'wf_cnd_cine_camera_controlled desc', 'wired_condition', '48', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_cnd_cine_no_camera_control', 19679, 'WIRED Negative Condition: Camera Is Not Controlled', 'wf_cnd_cine_no_camera_control desc', 'wired_condition', '51', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_cnd_not_user_has_effect', 19680, 'WIRED Negative Condition: User Does Not Have Effect', 'wf_cnd_not_user_has_effect desc', 'wired_condition', '52', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_cnd_user_has_effect', 19683, 'WIRED Condition: User Has Effect', 'wf_cnd_user_has_effect desc', 'wired_condition', '49', 1, 1, 0.65, 'wired', 'wired'),
    ('wf_trg_cine_skip_camera', 19684, 'WIRED Trigger: User Skips Camera Control', 'wf_trg_cine_skip_camera desc', 'wired_trigger', '34', 1, 1, 0.65, 'wired', 'wired');

INSERT INTO furniture (item_name, public_name, type, width, length, stack_height, can_stack, can_sit, is_walkable, sprite_id,
    allow_recycle, allow_trade, allow_marketplace_sell, allow_gift, allow_inventory_stack, interaction_type, interaction_modes_count,
    vending_ids, height_adjustable, is_rare, has_furnidata, part_colors, revision, category, default_dir, xdim, ydim, name, description,
    ad_url, excluded_dynamic, custom_params, special_type, can_stand_on, can_sit_on, can_lay_on, can_put_stuff_on, height, furni_line,
    environment, rare, tradeable, recyclable)
SELECT c.item_name, c.name, 's', 1, 1, c.height, 1, 0, c.can_stand_on, c.sprite_id,
    1, 1, 1, 1, 1, c.interaction, 1,
    '0', '0', 0, 1, NULL, 76351, c.category, 0, 1, 1, c.name, c.description,
    NULL, 0, c.custom_params, c.special_type, c.can_stand_on, 0, 0, 1, c.height, c.furni_line,
    NULL, 0, 1, 1
FROM cinematic_201 c
WHERE NOT EXISTS (
    SELECT 1 FROM furniture f
    WHERE f.item_name = c.item_name OR f.furnidata_classname = c.item_name
       OR (f.type = 's' AND f.furnidata_sprite_id = c.sprite_id))
ORDER BY c.sprite_id;

INSERT INTO furniture (item_name, public_name, type, width, length, stack_height, can_stack, can_sit, is_walkable, sprite_id,
    allow_recycle, allow_trade, allow_marketplace_sell, allow_gift, allow_inventory_stack, interaction_type, interaction_modes_count,
    vending_ids, height_adjustable, is_rare, has_furnidata, part_colors, revision, category, default_dir, xdim, ydim, name, description,
    ad_url, excluded_dynamic, custom_params, special_type, can_stand_on, can_sit_on, can_lay_on, can_put_stuff_on, height, furni_line,
    environment, rare, tradeable, recyclable)
SELECT 'conf_camera_disable', 'Camera Disabler', 's', 1, 1, 1, 0, 0, 0, 19653,
    1, 1, 1, 1, 1, 'camera_disable', 2,
    '0', '0', 0, 1, NULL, 76351, 'other', 0, 1, 1, 'Camera Disabler', 'conf_camera_disable desc',
    NULL, 0, NULL, 1, 0, 0, 0, 0, 1, 'configuration',
    NULL, 0, 1, 1
FROM DUAL
WHERE NOT EXISTS (
    SELECT 1 FROM furniture f
    WHERE f.item_name = 'conf_camera_disable' OR f.furnidata_classname = 'conf_camera_disable'
       OR (f.type = 's' AND f.furnidata_sprite_id = 19653));

DROP TEMPORARY TABLE cinematic_201;

COMMIT;
