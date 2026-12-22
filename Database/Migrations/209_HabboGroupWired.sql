-- Turns Plus's early group wired boxes into Habbo's: names, furnidata, editor codes, settings, offers and places in both catalogues.
-- The furniture rows keep their id, so placed, owned, traded and wrapped boxes stay as they are.
-- When the hotel already has its own furnidata row for a classname, that row stays and ours shows the same furni.
-- When another furni of the hotel uses Habbo's sprite id, the box keeps its old one.
-- The offers keep their price and their pages. An offer id that another offer took is skipped, and the box keeps its old offer id.
-- An offer the hotel moved on a Wired page stays there. The others go to Habbo's places, and New Additions gets the three first.
-- A trigger that waited for a group from the list without one never fired. It gets group 0, which matches no group.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

CREATE TEMPORARY TABLE group_boxes_209 (
    seq INT NOT NULL PRIMARY KEY,
    old_name VARCHAR(70) NOT NULL,
    item_name VARCHAR(70) NOT NULL,
    sprite_id INT NOT NULL,
    name VARCHAR(56) NOT NULL,
    code INT NOT NULL,
    habbo_offer INT NOT NULL,
    cost_credits INT UNSIGNED NOT NULL,
    page_link VARCHAR(128) NOT NULL,
    after_offer INT NOT NULL COMMENT 'the offer before the box on Habbo',
    old_neighbour VARCHAR(100) NOT NULL COMMENT 'the offer before the old place',
    old_sprite INT NULL,
    furniture_id INT UNSIGNED NULL,
    offer_id INT NULL
) ENGINE=MEMORY;
INSERT INTO group_boxes_209 (seq, old_name, item_name, sprite_id, name, code, habbo_offer, cost_credits, page_link, after_offer, old_neighbour) VALUES
    (1, 'wf_trg_group_membership', 'wf_trg_group_membership', 19686, 'WIRED Trigger: Group membership changed', 31, 35664, 5,
        'wired_triggers', 28108, 'wf_trg_receive_dataframe'),
    (2, 'wf_act_invite_to_group', 'wf_act_invite_group', 19670, 'WIRED Effect: Invite to group', 65, 35648, 7,
        'wired_effects', 16064, 'wf_act_neg_log'),
    (3, 'wf_act_remove_from_group', 'wf_act_remove_group', 19675, 'WIRED Effect: Remove from group', 66, 35653, 7,
        'wired_effects', 16064, 'wf_act_neg_log');

-- 1. Furniture

UPDATE group_boxes_209 b SET
    b.old_sprite = (SELECT MIN(f.sprite_id) FROM furniture f WHERE f.type = 's' AND f.item_name = b.old_name),
    b.furniture_id = (SELECT MIN(f.id) FROM furniture f WHERE f.type = 's' AND f.item_name = b.old_name);

UPDATE group_boxes_209 b
JOIN furniture own ON own.furnidata_classname = b.item_name AND own.item_name <> b.old_name
JOIN furniture f ON f.type = 's' AND f.item_name = b.old_name
SET b.sprite_id = own.sprite_id, f.has_furnidata = 0;

UPDATE group_boxes_209 b
JOIN furniture other ON other.type = 's' AND other.furnidata_sprite_id = b.sprite_id AND other.item_name NOT IN (b.old_name, b.item_name)
SET b.sprite_id = b.old_sprite
WHERE b.old_sprite IS NOT NULL;

UPDATE furniture f
JOIN group_boxes_209 b ON b.old_name = f.item_name
SET f.item_name = b.item_name, f.sprite_id = b.sprite_id, f.public_name = b.name, f.name = b.name, f.description = CONCAT(b.item_name, ' desc'),
    f.revision = 76351, f.custom_params = b.code, f.stack_height = 0.65, f.height = 0.65, f.is_walkable = 1, f.can_stand_on = 1
WHERE f.type = 's';

UPDATE group_boxes_209 b SET b.furniture_id = (SELECT MIN(f.id) FROM furniture f WHERE f.type = 's' AND f.item_name = b.item_name)
WHERE b.furniture_id IS NULL;

-- 2. Marketplace offers and prices

UPDATE catalog_marketplace_offers o
JOIN furniture f ON f.id = o.item_id AND f.type = 's'
JOIN group_boxes_209 b ON b.item_name = f.item_name
SET o.sprite_id = f.sprite_id;

UPDATE marketplace_sales s JOIN group_boxes_209 b ON b.old_sprite = s.sprite_id SET s.sprite_id = b.sprite_id WHERE s.item_type = 1;
UPDATE IGNORE marketplace_daily_sales s JOIN group_boxes_209 b ON b.old_sprite = s.sprite_id SET s.sprite_id = b.sprite_id WHERE s.item_type = 1;
UPDATE IGNORE catalog_marketplace_data d JOIN group_boxes_209 b ON b.old_sprite = d.sprite SET d.sprite = b.sprite_id;

-- 3. Saved settings. The old trigger had [group mode, group id, change] and no text.

UPDATE wired_item_configurations w
JOIN group_boxes_209 b ON b.old_name = w.box_name
SET w.box_name = b.item_name,
    w.configuration = IF(b.code = 31,
        JSON_SET(w.configuration, '$.NativeCode', b.code,
            '$.Text', IF(JSON_VALUE(w.configuration, '$.OwnedIntParams[0]') = '1', JSON_VALUE(w.configuration, '$.OwnedIntParams[1]'), ''),
            '$.OwnedIntParams', JSON_ARRAY(CAST(JSON_VALUE(w.configuration, '$.OwnedIntParams[2]') AS INTEGER))),
        JSON_SET(w.configuration, '$.NativeCode', b.code))
WHERE JSON_VALUE(w.configuration, '$.NativeCode') IN ('9000', '9001');

-- 4. Offers. Ours is the offer with the box's name that sells one box and nothing else.

CREATE TEMPORARY TABLE group_offers_209 (offer_id INT NOT NULL PRIMARY KEY, seq INT NOT NULL) ENGINE=MEMORY;
INSERT INTO group_offers_209 (offer_id, seq)
SELECT o.id, b.seq
FROM group_boxes_209 b
JOIN catalog_offers o ON o.localization_key IN (b.old_name, b.item_name)
JOIN catalog_offer_products op ON op.offer_id = o.id
JOIN furniture own ON own.id = b.furniture_id
LEFT JOIN furniture f ON f.id = op.furniture_id AND f.type = 's' AND f.item_name = b.item_name AND f.interaction_type = own.interaction_type
GROUP BY o.id, b.seq
HAVING COUNT(*) = 1 AND COUNT(f.id) = 1 AND MAX(op.product_type) = 'furni' AND MAX(op.amount) = 1;

UPDATE catalog_offers o JOIN group_boxes_209 b ON b.old_name = o.localization_key SET o.localization_key = b.item_name;

-- Habbo's offer when the hotel has it, else the oldest one.
UPDATE group_boxes_209 b SET b.offer_id = (
    SELECT g.offer_id FROM group_offers_209 g WHERE g.seq = b.seq ORDER BY g.offer_id <> b.habbo_offer, g.offer_id LIMIT 1);

DROP TEMPORARY TABLE group_offers_209;

UPDATE group_boxes_209 b JOIN catalog_offers o ON o.id = b.habbo_offer SET b.habbo_offer = b.offer_id WHERE b.offer_id <> b.habbo_offer;
UPDATE catalog_promotions p JOIN group_boxes_209 b ON b.offer_id = p.offer_id SET p.offer_id = b.habbo_offer;
UPDATE catalog_offers o JOIN group_boxes_209 b ON b.offer_id = o.id SET o.id = b.habbo_offer WHERE o.id <> b.habbo_offer;
UPDATE group_boxes_209 SET offer_id = habbo_offer WHERE offer_id IS NOT NULL;

INSERT INTO catalog_offers (id, localization_key, cost_credits)
SELECT b.habbo_offer, b.item_name, b.cost_credits
FROM group_boxes_209 b
WHERE b.offer_id IS NULL AND b.furniture_id IS NOT NULL
  AND EXISTS (SELECT 1 FROM catalog_pages p WHERE p.link IN ('wired_new', b.page_link))
  AND NOT EXISTS (SELECT 1 FROM catalog_offers o WHERE o.id = b.habbo_offer);

INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id, amount, extra_param)
SELECT b.habbo_offer, 0, 'furni', b.furniture_id, 1, ''
FROM group_boxes_209 b
JOIN catalog_offers o ON o.id = b.habbo_offer AND o.localization_key = b.item_name
WHERE b.offer_id IS NULL AND NOT EXISTS (SELECT 1 FROM catalog_offer_products op WHERE op.offer_id = o.id);

UPDATE group_boxes_209 b
JOIN catalog_offers o ON o.id = b.habbo_offer AND o.localization_key = b.item_name
JOIN catalog_offer_products op ON op.offer_id = o.id AND op.furniture_id = b.furniture_id
SET b.offer_id = o.id
WHERE b.offer_id IS NULL;

-- 5. Places. A box that still stands at its old place leaves it first.

DELETE po FROM catalog_page_offers po
JOIN catalog_pages p ON p.id = po.page_id
JOIN group_boxes_209 b ON b.offer_id = po.offer_id AND b.page_link = p.link
JOIN (
    SELECT x.page_id, x.offer_id, LAG(o.localization_key) OVER page_order AS first_before, LAG(o.localization_key, 2) OVER page_order AS second_before
    FROM catalog_page_offers x JOIN catalog_offers o ON o.id = x.offer_id
    WINDOW page_order AS (PARTITION BY x.page_id ORDER BY x.position, x.offer_id)) placed ON placed.page_id = po.page_id AND placed.offer_id = po.offer_id
WHERE placed.first_before = b.old_neighbour OR placed.first_before = 'wf_act_invite_group' AND placed.second_before = b.old_neighbour;

CREATE TEMPORARY TABLE group_places_209 (
    page_id INT NOT NULL,
    offer_id INT NOT NULL,
    seq INT NOT NULL,
    after_position INT NOT NULL,
    PRIMARY KEY (page_id, offer_id)
) ENGINE=MEMORY;
INSERT INTO group_places_209 (page_id, offer_id, seq, after_position)
SELECT p.id, b.offer_id, b.seq, IF(p.link = 'wired_new', -1, COALESCE(
    (SELECT a.position FROM catalog_page_offers a WHERE a.page_id = p.id AND a.offer_id = b.after_offer),
    (SELECT MAX(m.position) FROM catalog_page_offers m WHERE m.page_id = p.id), -1))
FROM group_boxes_209 b
JOIN catalog_pages p ON p.link IN ('wired_new', b.page_link)
WHERE b.offer_id IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM catalog_page_offers po WHERE po.page_id = p.id AND po.offer_id = b.offer_id);

UPDATE catalog_page_offers po
JOIN (
    SELECT p.page_id, p.offer_id, COUNT(*) AS places FROM catalog_page_offers p
    JOIN group_places_209 l ON l.page_id = p.page_id AND l.after_position < p.position
    GROUP BY p.page_id, p.offer_id) moved ON moved.page_id = po.page_id AND moved.offer_id = po.offer_id
SET po.position = po.position + moved.places;

INSERT INTO catalog_page_offers (page_id, offer_id, position)
SELECT l.page_id, l.offer_id, l.after_position + ROW_NUMBER() OVER (PARTITION BY l.page_id ORDER BY l.after_position, l.seq)
FROM group_places_209 l;

DROP TEMPORARY TABLE group_places_209;
DROP TEMPORARY TABLE group_boxes_209;

COMMIT;
