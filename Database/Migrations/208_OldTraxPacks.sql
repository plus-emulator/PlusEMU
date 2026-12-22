-- Four older Trax packs come back to the end of the normal Wired Extras page, like Habbo.
-- A hotel's own offer on one of the ids stays, and a pack the hotel does not have is skipped.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

CREATE TEMPORARY TABLE trax_packs_208 (
    offer_id INT NOT NULL PRIMARY KEY,
    page_id INT NOT NULL,
    item_name VARCHAR(70) NOT NULL,
    furniture_id INT UNSIGNED NOT NULL
) ENGINE=MEMORY;
INSERT INTO trax_packs_208 (offer_id, page_id, item_name, furniture_id)
SELECT v.offer_id, p.id, v.item_name, MIN(f.id)
FROM (SELECT 1331 AS offer_id, 'sound_set_5' AS item_name UNION ALL SELECT 1332, 'sound_set_6'
    UNION ALL SELECT 1333, 'sound_set_7' UNION ALL SELECT 1373, 'sound_set_24') v
JOIN furniture f ON f.type = 's' AND f.item_name = v.item_name
JOIN (SELECT MIN(id) AS id FROM catalog_pages WHERE link = 'wired_extras' AND catalog_mode = 'NORMAL') p ON p.id IS NOT NULL
WHERE NOT EXISTS (SELECT 1 FROM catalog_offers o WHERE o.id = v.offer_id)
GROUP BY v.offer_id, p.id, v.item_name;

INSERT INTO catalog_offers (id, localization_key, cost_credits)
SELECT offer_id, CONCAT('A0 ', item_name), 5 FROM trax_packs_208;

INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id, amount, extra_param)
SELECT offer_id, 0, 'furni', furniture_id, 1, '' FROM trax_packs_208;

INSERT INTO catalog_page_offers (page_id, offer_id, position)
SELECT t.page_id, t.offer_id, COALESCE((SELECT MAX(po.position) FROM catalog_page_offers po WHERE po.page_id = t.page_id), -1)
    + ROW_NUMBER() OVER (ORDER BY t.offer_id)
FROM trax_packs_208 t;

DROP TEMPORARY TABLE trax_packs_208;

COMMIT;
