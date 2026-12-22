-- Puts the catalogue in Habbo's order, in both catalogues.
-- Many of these places come from new hotels whose first start ran older migrations over a newer catalogue.
-- New Additions keeps only what Habbo lists there. The older offers stay on their own Wired pages.
-- Wired Add-Ons gets the Context Menu Item, last on the page.
-- The places below only change when every listed offer or page of that page still stands at its old position. So the order a hotel made
-- itself stays.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

-- 1. New Additions

CREATE TEMPORARY TABLE old_additions_206 (
    seq INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    offer_key VARCHAR(100) NOT NULL
) ENGINE=MEMORY;
INSERT INTO old_additions_206 (offer_key) VALUES
    ('wf_link'), ('wf_trg_receive_message'), ('wf_act_send_message'), ('wf_trg_receive_dataframe'), ('wf_act_send_dataframe'),
    ('wf_xtra_link_speaker'), ('wf_trg_room_initializes'), ('wf_act_set_visibility'), ('wf_act_set_highlight'), ('wf_xtra_var_share'),
    ('wf_xtra_var_import'), ('wf_var_pointer'), ('wf_xtra_var_web_api'), ('wf_xtra_var_web_api_deal1'), ('conf_chooser_disable'),
    ('wf_xtra_var_leaderboard'), ('wf_label'), ('wf_xtra_varfx_hp'), ('wf_xtra_varfx_prog'), ('wf_xtra_varfx_status'), ('wf_xtra_varfx_levelling'),
    ('wf_xtra_varfx_number'), ('wf_xtra_varfx_boss');

-- An offer only leaves when the page still has these offers in our order and the offer is also on another page of the same catalogue.
CREATE TEMPORARY TABLE leaving_206 (page_id INT NOT NULL, offer_id INT NOT NULL, PRIMARY KEY (page_id, offer_id)) ENGINE=MEMORY;
INSERT INTO leaving_206 (page_id, offer_id)
SELECT po.page_id, po.offer_id
FROM (
    SELECT p.id, p.catalog_mode FROM catalog_pages p
    JOIN catalog_page_offers x ON x.page_id = p.id
    JOIN catalog_offers o ON o.id = x.offer_id
    JOIN old_additions_206 a ON a.offer_key = o.localization_key
    WHERE p.link = 'wired_new'
    GROUP BY p.id, p.catalog_mode
    HAVING GROUP_CONCAT(a.seq ORDER BY x.position, x.offer_id) = GROUP_CONCAT(a.seq ORDER BY a.seq)) page
JOIN catalog_page_offers po ON po.page_id = page.id
JOIN catalog_offers o ON o.id = po.offer_id
JOIN old_additions_206 a ON a.offer_key = o.localization_key
WHERE EXISTS (
    SELECT 1 FROM catalog_page_offers other JOIN catalog_pages q ON q.id = other.page_id
    WHERE other.offer_id = po.offer_id AND other.page_id <> po.page_id AND q.catalog_mode = page.catalog_mode AND q.enabled = 1);

-- Some new hotels got the two context menu offers behind the Wired UI offers.
UPDATE catalog_page_offers po
JOIN catalog_pages p ON p.id = po.page_id
JOIN (SELECT DISTINCT page_id FROM leaving_206) page ON page.page_id = po.page_id
SET po.position = po.position - 17
WHERE (p.catalog_mode, po.offer_id, po.position) IN
    (('NORMAL', 35672, 37), ('NORMAL', 35663, 38), ('BUILDERS_CLUB', 35672, 35), ('BUILDERS_CLUB', 35663, 36));

DELETE po FROM catalog_page_offers po JOIN leaving_206 l ON l.page_id = po.page_id AND l.offer_id = po.offer_id;

UPDATE catalog_page_offers po
JOIN (
    SELECT page_id, offer_id, ROW_NUMBER() OVER (PARTITION BY page_id ORDER BY position, offer_id) - 1 AS place
    FROM catalog_page_offers WHERE page_id IN (SELECT page_id FROM leaving_206)) r ON r.page_id = po.page_id AND r.offer_id = po.offer_id
SET po.position = r.place;

DROP TEMPORARY TABLE leaving_206;
DROP TEMPORARY TABLE old_additions_206;

-- 2. Wired Add-Ons

INSERT INTO catalog_page_offers (page_id, offer_id, position)
SELECT p.id, o.id, (SELECT COALESCE(MAX(po.position), -1) + 1 FROM catalog_page_offers po WHERE po.page_id = p.id)
FROM catalog_pages p
JOIN catalog_offers o ON o.id = 35672 AND o.localization_key = 'wf_xtra_context_menu_item'
WHERE p.link = 'wired_addons' AND NOT EXISTS (SELECT 1 FROM catalog_page_offers po WHERE po.page_id = p.id AND po.offer_id = o.id);

-- 3. Offers on other pages. An empty catalogue means both.

CREATE TEMPORARY TABLE offer_places_206 (
    catalog_mode VARCHAR(16) NOT NULL,
    page_link VARCHAR(128) NOT NULL,
    offer_key VARCHAR(100) NOT NULL,
    old_position INT NOT NULL,
    new_position INT NOT NULL
) ENGINE=MEMORY;
INSERT INTO offer_places_206 (catalog_mode, page_link, offer_key, old_position, new_position) VALUES
    ('', 'wired_triggers', 'wf_trg_collision', 14, 15), ('', 'wired_triggers', 'wf_trg_recv_signal', 15, 16),
    ('', 'wired_triggers', 'wf_trg_clock_counter', 16, 17), ('', 'wired_triggers', 'wf_trg_game_ends', 17, 18),
    ('', 'wired_triggers', 'wf_trg_game_starts', 18, 19), ('', 'wired_triggers', 'wf_trg_score_achieved', 19, 20),
    ('', 'wired_triggers', 'wf_trg_room_initializes', 20, 21), ('', 'wired_triggers', 'wf_trg_receive_message', 21, 22),
    ('', 'wired_triggers', 'wf_trg_receive_dataframe', 22, 23), ('', 'wired_triggers', 'wf_trg_group_membership', 23, 24),
    ('', 'wired_triggers', 'wf_trg_click_context_menu', 24, 14),
    ('', 'configitems', 'conf_queue_speed', 0, 2), ('', 'configitems', 'conf_invis_control', 1, 0), ('', 'configitems', 'conf_handitem_block', 2, 3),
    ('', 'configitems', 'conf_wired_disable', 3, 6), ('', 'configitems', 'conf_area_hide', 4, 1), ('', 'configitems', 'conf_chooser_disable', 5, 4),
    ('', 'configitems', 'conf_pet_movement_disable', 6, 5),
    ('NORMAL', 'ducket_furni', 'ducket_c26_plantpot', 0, 4), ('NORMAL', 'ducket_furni', 'ducket_c26_birdfeeder', 1, 5),
    ('NORMAL', 'ducket_furni', 'ducket_c27_wateringcan', 2, 6), ('NORMAL', 'ducket_furni', 'ducket_c27_tinygreenhouse', 3, 7),
    ('NORMAL', 'ducket_furni', 'ducket_c26_acorndecor', 4, 0), ('NORMAL', 'ducket_furni', 'clothing_acornkeyring', 5, 1),
    ('NORMAL', 'ducket_furni', 'clothing_autumnberet2', 6, 2), ('NORMAL', 'ducket_furni', 'clothing_acornbackpack', 7, 3),
    ('NORMAL', 'ducket_diamonds', 'dia_c26_plantpot', 0, 4), ('NORMAL', 'ducket_diamonds', 'dia_c27_wateringcan', 1, 5),
    ('NORMAL', 'ducket_diamonds', 'dia_c26_birdfeeder', 2, 6), ('NORMAL', 'ducket_diamonds', 'dia_c27_tinygreenhouse', 3, 7),
    ('NORMAL', 'ducket_diamonds', 'dia_c26_acorndecor', 4, 0), ('NORMAL', 'ducket_diamonds', 'dia_c26_acornkeyring', 5, 1),
    ('NORMAL', 'ducket_diamonds', 'dia_c26_autumnberet2', 6, 2), ('NORMAL', 'ducket_diamonds', 'dia_c26_acornbackpack', 7, 3),
    ('BUILDERS_CLUB', 'dynamic_product_category_chair', 'bw_sofa_p', 113, 114),
    ('BUILDERS_CLUB', 'dynamic_product_category_chair', 'bw_mttrss_p', 114, 113);

UPDATE catalog_page_offers po
JOIN (
    SELECT p.id AS page_id, o.offer_id, l.new_position,
        COUNT(*) OVER (PARTITION BY p.id) AS listed, COUNT(o.offer_id) OVER (PARTITION BY p.id) AS unchanged
    FROM offer_places_206 l
    JOIN catalog_pages p ON p.link = l.page_link AND l.catalog_mode IN ('', p.catalog_mode)
    LEFT JOIN (SELECT x.page_id, x.offer_id, x.position, c.localization_key FROM catalog_page_offers x JOIN catalog_offers c ON c.id = x.offer_id) o
        ON o.page_id = p.id AND o.localization_key = l.offer_key AND o.position = l.old_position) r
    ON r.page_id = po.page_id AND r.offer_id = po.offer_id AND r.listed = r.unchanged
SET po.position = r.new_position;

DROP TEMPORARY TABLE offer_places_206;

-- 4. Staff pages. The offers move up by a number of places, and those past the end go first. The hash covers the offer keys in the old
-- order, so a block the hotel changed stays the same.

CREATE TEMPORARY TABLE staff_blocks_206 (
    caption VARCHAR(128) NOT NULL,
    first_position INT NOT NULL,
    size INT NOT NULL,
    moved INT NOT NULL,
    keys_hash CHAR(32) NOT NULL
) ENGINE=MEMORY;
INSERT INTO staff_blocks_206 (caption, first_position, size, moved, keys_hash) VALUES
    ('Nft2026', 190, 41, 40, 'cd0484baf55c60c9a80f125845af8a3a'),
    ('Nft2026', 190, 44, 40, '796ea17ac6f18422d33f4306c218e15d'),
    ('Nftmint', 460, 38, 21, 'aec861acab1b7e008128fa9a51781e68');

UPDATE catalog_page_offers po
JOIN (
    SELECT p.id AS page_id, b.first_position, b.size, b.moved
    FROM staff_blocks_206 b
    JOIN catalog_pages p ON p.caption = b.caption AND p.link IS NULL AND p.catalog_mode = 'NORMAL'
    JOIN catalog_pages parent ON parent.id = p.parent_id AND parent.caption = 'Other'
    JOIN catalog_page_offers x ON x.page_id = p.id AND x.position >= b.first_position AND x.position < b.first_position + b.size
    JOIN catalog_offers o ON o.id = x.offer_id
    GROUP BY p.id, b.first_position, b.size, b.moved, b.keys_hash
    HAVING MD5(GROUP_CONCAT(o.localization_key ORDER BY x.position, x.offer_id)) = b.keys_hash) r
    ON r.page_id = po.page_id AND po.position >= r.first_position AND po.position < r.first_position + r.size
SET po.position = r.first_position + MOD(po.position - r.first_position + r.moved, r.size);

DROP TEMPORARY TABLE staff_blocks_206;

-- 5. Pages. A page without a link is named by its caption.

CREATE TEMPORARY TABLE page_places_206 (
    catalog_mode VARCHAR(16) NOT NULL,
    parent VARCHAR(128) NOT NULL,
    page VARCHAR(128) NOT NULL,
    old_position INT NOT NULL,
    new_position INT NOT NULL
) ENGINE=MEMORY;
INSERT INTO page_places_206 (catalog_mode, parent, page, old_position, new_position) VALUES
    ('NORMAL', '2020_hotnow', 'nov26gamefurni', 0, 4), ('NORMAL', '2020_hotnow', 'nov26clothcrackb', 1, 5),
    ('NORMAL', '2020_hotnow', 'nov26furni', 2, 6), ('NORMAL', '2020_hotnow', 'nov26craft', 3, 7), ('NORMAL', '2020_hotnow', 'nov26crackb', 4, 8),
    ('NORMAL', '2020_hotnow', 'xmas12_mysterybox', 5, 9), ('NORMAL', '2020_hotnow', 'hween26sc', 6, 10),
    ('NORMAL', '2020_hotnow', 'xmas26themepark', 7, 0), ('NORMAL', '2020_hotnow', 'xmas26furni', 8, 1), ('NORMAL', '2020_hotnow', 'xmas26sc', 9, 2),
    ('NORMAL', '2020_hotnow', 'xmas16old', 10, 3),
    ('BUILDERS_CLUB', '2020_hotnow', 'nov26gamefurni', 0, 3), ('BUILDERS_CLUB', '2020_hotnow', 'nov26furni', 1, 4),
    ('BUILDERS_CLUB', '2020_hotnow', 'xmas26furni', 2, 0), ('BUILDERS_CLUB', '2020_hotnow', 'xmas24old', 3, 1),
    ('BUILDERS_CLUB', '2020_hotnow', 'xmas16old', 4, 2),
    ('NORMAL', '2020_roombundles', 'anc_jungle_bundle2', 0, 2), ('NORMAL', '2020_roombundles', 'anc_jungle_bundle', 1, 3),
    ('NORMAL', '2020_roombundles', 'apr18army', 2, 4), ('NORMAL', '2020_roombundles', 'apr18army2', 3, 5),
    ('NORMAL', '2020_roombundles', 'xmas23cocoabundle', 4, 0), ('NORMAL', '2020_roombundles', 'xmas23cocoabundle2', 5, 1),
    ('NORMAL', 'pets_info', 'pet_pigeon_white', 0, 1), ('NORMAL', 'pets_info', 'pet_pigeon_black', 1, 2),
    ('NORMAL', 'pets_info', 'pet_bunnyblack', 2, 3), ('NORMAL', 'pets_info', 'candyland15_obbah', 3, 0),
    ('NORMAL', 'staff', 'xmas26r2', 33, 36), ('NORMAL', 'staff', 'xmas16common', 34, 37), ('NORMAL', 'staff', 'xmas16common2', 35, 38),
    ('NORMAL', 'staff', 'nov26_weaponcase', 36, 33), ('NORMAL', 'staff', 'nov26r2', 38, 35),
    ('NORMAL', 'Other', 'Credit_furni', 110, 111), ('NORMAL', 'Other', 'Crystal', 110, 111), ('NORMAL', 'Other', 'Habbo_club_gifts', 110, 111),
    ('NORMAL', 'Other', 'Hygge', 110, 111), ('NORMAL', 'Other', 'Newyear_2027', 110, 111), ('NORMAL', 'Other', 'Nft2027', 110, 111),
    ('NORMAL', 'Other', 'Nftmerch', 110, 111), ('NORMAL', 'Other', 'Configuration', 111, 110), ('NORMAL', 'Other', 'Drago', 111, 110),
    ('NORMAL', 'Other', 'Newbie', 111, 110), ('NORMAL', 'Other', 'Xmas2026', 111, 110),
    ('NORMAL', 'habbo_club_desktop', 'bchc_boxes', 1, 5), ('NORMAL', 'habbo_club_desktop', 'builders_club_frontpage', 2, 1),
    ('NORMAL', 'habbo_club_desktop', 'builders_club_membership', 3, 2), ('NORMAL', 'habbo_club_desktop', 'loyalty_bc', 4, 3),
    ('NORMAL', 'habbo_club_desktop', 'builders_upgrades', 5, 4);

UPDATE catalog_pages p
JOIN (
    SELECT c.id, l.new_position,
        COUNT(*) OVER (PARTITION BY parent.id) AS listed, COUNT(c.id) OVER (PARTITION BY parent.id) AS unchanged
    FROM page_places_206 l
    JOIN catalog_pages parent ON COALESCE(parent.link, parent.caption) = l.parent AND parent.catalog_mode = l.catalog_mode
    LEFT JOIN catalog_pages c ON c.parent_id = parent.id AND COALESCE(c.link, c.caption) = l.page AND c.position = l.old_position) r
    ON r.id = p.id AND r.listed = r.unchanged
SET p.position = r.new_position;

DROP TEMPORARY TABLE page_places_206;

COMMIT;
