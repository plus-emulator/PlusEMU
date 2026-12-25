-- Habbo's Give User Effect, User Has Effect, User Does Not Have Effect, Move Furni Towards and Set Speech Visibility boxes, with Habbo's
-- furnidata, offer ids, prices and places in both catalogues. Also the effect of the furni that give one, for the effect boxes.
-- A hotel that already has the classname, or a furnidata row on the same sprite id, keeps its own row.
-- An offer goes after the same offer as on Habbo, or last when the page does not have that offer. Offers already on a page stay in
-- their order. A page the hotel does not have is skipped, and so is an offer id that another offer took.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

-- 1. Furniture

CREATE TEMPORARY TABLE user_boxes_216 (
    item_name VARCHAR(70) NOT NULL PRIMARY KEY,
    sprite_id INT NOT NULL,
    name VARCHAR(56) NOT NULL,
    interaction VARCHAR(25) NOT NULL,
    code INT NOT NULL,
    default_dir INT NOT NULL,
    offer_id INT NOT NULL,
    cost_credits INT UNSIGNED NOT NULL,
    furniture_id INT UNSIGNED NULL
) ENGINE=MEMORY;
INSERT INTO user_boxes_216 (item_name, sprite_id, name, interaction, code, default_dir, offer_id, cost_credits) VALUES
    ('wf_act_give_user_effect', 19668, 'WIRED Effect: Give User Effect', 'wired_effect', 83, 0, 35646, 8),
    ('wf_act_move_furni_towards', 19671, 'WIRED Effect: Move Furni Towards', 'wired_effect', 81, 0, 35649, 8),
    ('wf_act_set_speech_visibility', 19676, 'WIRED Effect: Set Speech Visibility', 'wired_effect', 82, 2, 35654, 6),
    ('wf_cnd_not_user_has_effect', 19680, 'WIRED Negative Condition: User Does Not Have Effect', 'wired_condition', 52, 2, 35658, 5),
    ('wf_cnd_user_has_effect', 19683, 'WIRED Condition: User Has Effect', 'wired_condition', 49, 2, 35661, 5);

INSERT INTO furniture (item_name, public_name, type, width, length, stack_height, can_stack, can_sit, is_walkable, sprite_id,
    allow_recycle, allow_trade, allow_marketplace_sell, allow_gift, allow_inventory_stack, interaction_type, interaction_modes_count,
    vending_ids, height_adjustable, is_rare, has_furnidata, part_colors, revision, category, default_dir, xdim, ydim, name, description,
    ad_url, excluded_dynamic, custom_params, special_type, can_stand_on, can_sit_on, can_lay_on, can_put_stuff_on, height, furni_line,
    environment, rare, tradeable, recyclable)
SELECT b.item_name, b.name, 's', 1, 1, 0.65, 1, 0, 1, b.sprite_id,
    1, 1, 1, 1, 1, b.interaction, 1,
    '0', '0', 0, 1, NULL, 76351, 'wired', b.default_dir, 1, 1, b.name, CONCAT(b.item_name, ' desc'),
    NULL, 0, b.code, 1, 1, 0, 0, 1, 0.65, 'wired',
    NULL, 0, 1, 1
FROM user_boxes_216 b
WHERE NOT EXISTS (
    SELECT 1 FROM furniture f
    WHERE f.item_name = b.item_name OR f.furnidata_classname = b.item_name
       OR (f.type = 's' AND f.furnidata_sprite_id = b.sprite_id))
ORDER BY b.sprite_id;

UPDATE user_boxes_216 b SET b.furniture_id = (SELECT MIN(f.id) FROM furniture f WHERE f.type = 's' AND f.item_name = b.item_name);

-- 2. Furni that give an effect. Water makes a user swim with its own effect.

CREATE TEMPORARY TABLE effect_furni_216 (
    item_name VARCHAR(70) NOT NULL PRIMARY KEY,
    effect_id INT NOT NULL,
    water TINYINT NOT NULL
) ENGINE=MEMORY;
INSERT INTO effect_furni_216 (item_name, effect_id, water) VALUES
    ('bw_nt_water_2', 28, 1), ('bw_water_1', 30, 1), ('bw_water_2', 28, 1), ('dream_c24_waterfloor', 30, 1), ('hotel_c18_pool', 29, 1),
    ('jp_c22_water', 28, 1), ('jungle_c16_watertile', 30, 1), ('jungle_c16_watertrap', 28, 0), ('seaside_c26_rainbowwater', 28, 1),
    ('stackable_water', 30, 1), ('stellar_c23_galaxywater', 29, 1), ('sunsetcafe_c20_shallow', 30, 1), ('thai_c21_crystalwater', 28, 1),
    ('uni_wobench', 114, 0), ('val13_water', 28, 1), ('val15_water', 30, 1);

-- A furni that the hotel gave another use keeps it.
UPDATE furniture f JOIN effect_furni_216 e ON e.item_name = f.item_name
SET f.effect_id = e.effect_id, f.interaction_type = IF(e.water = 1, 'water', f.interaction_type)
WHERE f.type = 's' AND f.effect_id = 0 AND f.interaction_type IN ('default', 'water', 'bed');

UPDATE furniture SET effect_id = 0 WHERE type = 's' AND item_name = 'hc_bigvase' AND effect_id = 25 AND interaction_type = 'default';

DROP TEMPORARY TABLE effect_furni_216;

-- 3. Places. after_offer: NULL is first on the page.

CREATE TEMPORARY TABLE user_links_216 (
    seq INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    page_link VARCHAR(128) NOT NULL,
    offer_id INT NOT NULL,
    after_offer INT NULL
) ENGINE=MEMORY;
INSERT INTO user_links_216 (page_link, offer_id, after_offer) VALUES
    ('wired_new', 35646, NULL), ('wired_new', 35661, NULL), ('wired_new', 35658, NULL), ('wired_new', 35654, NULL), ('wired_new', 35649, NULL),
    ('wired_effects', 35646, 35652), ('wired_effects', 35654, 31666), ('wired_effects', 35649, 28110),
    ('wired_conditions', 35661, 9127), ('wired_conditions', 35658, 13122);

CREATE TEMPORARY TABLE user_places_216 (
    page_id INT NOT NULL,
    offer_id INT NOT NULL,
    seq INT NOT NULL,
    after_position INT NOT NULL,
    PRIMARY KEY (page_id, offer_id)
) ENGINE=MEMORY;
INSERT INTO user_places_216 (page_id, offer_id, seq, after_position)
SELECT p.id, l.offer_id, l.seq, CASE WHEN l.after_offer IS NULL THEN -1 ELSE COALESCE(
    (SELECT a.position FROM catalog_page_offers a WHERE a.page_id = p.id AND a.offer_id = l.after_offer),
    (SELECT MAX(m.position) FROM catalog_page_offers m WHERE m.page_id = p.id), -1) END
FROM user_links_216 l
JOIN catalog_pages p ON p.link = l.page_link
WHERE NOT EXISTS (SELECT 1 FROM catalog_page_offers po WHERE po.page_id = p.id AND po.offer_id = l.offer_id);

DROP TEMPORARY TABLE user_links_216;

-- 4. Offers

INSERT INTO catalog_offers (id, localization_key, cost_credits, cost_points, points_type, club_level, bulk_purchase, enabled, preview_image)
SELECT b.offer_id, b.item_name, b.cost_credits, 0, 0, 0, 1, 1, ''
FROM user_boxes_216 b
WHERE b.furniture_id IS NOT NULL
  AND EXISTS (SELECT 1 FROM user_places_216 l WHERE l.offer_id = b.offer_id)
  AND NOT EXISTS (SELECT 1 FROM catalog_offers o WHERE o.id = b.offer_id);

INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id, amount, extra_param)
SELECT b.offer_id, 0, 'furni', b.furniture_id, 1, ''
FROM user_boxes_216 b
JOIN catalog_offers o ON o.id = b.offer_id AND o.localization_key = b.item_name
WHERE b.furniture_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM catalog_offer_products op WHERE op.offer_id = b.offer_id);

-- An offer counts as ours when it has our key and sells nothing but our furni.
DELETE l FROM user_places_216 l
JOIN user_boxes_216 b ON b.offer_id = l.offer_id
LEFT JOIN catalog_offers o ON o.id = b.offer_id AND o.localization_key = b.item_name
WHERE b.furniture_id IS NULL OR o.id IS NULL
   OR EXISTS (
       SELECT 1 FROM catalog_offer_products op
       WHERE op.offer_id = b.offer_id AND (op.product_type <> 'furni' OR NOT op.furniture_id <=> b.furniture_id));

DROP TEMPORARY TABLE user_boxes_216;

UPDATE catalog_page_offers po
JOIN (
    SELECT p.page_id, p.offer_id, COUNT(*) AS places FROM catalog_page_offers p
    JOIN user_places_216 l ON l.page_id = p.page_id AND l.after_position < p.position
    GROUP BY p.page_id, p.offer_id) moved ON moved.page_id = po.page_id AND moved.offer_id = po.offer_id
SET po.position = po.position + moved.places;

INSERT INTO catalog_page_offers (page_id, offer_id, position)
SELECT l.page_id, l.offer_id, l.after_position + ROW_NUMBER() OVER (PARTITION BY l.page_id ORDER BY l.after_position, l.seq)
FROM user_places_216 l;

DROP TEMPORARY TABLE user_places_216;

COMMIT;
