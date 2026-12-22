-- Puts Habbo's offers on New Additions back in order, on hotels whose first start mixed the older offers through the newer ones.
-- A page is only changed when two of these offers share a position and all of them still stand in one of the two mixed orders.
-- So a page the hotel ordered itself stays the same. An offer of the hotel keeps its place between the others.
-- Idempotent: reruns end in the same state.

START TRANSACTION;

CREATE TEMPORARY TABLE wired_new_206 (
    offer_id INT NOT NULL PRIMARY KEY,
    place INT NOT NULL,
    mixed_1 INT NOT NULL,
    mixed_2 INT NOT NULL
) ENGINE=MEMORY;
INSERT INTO wired_new_206 (offer_id, place, mixed_1, mixed_2) VALUES
    (35652, 0, 0, 0), (35633, 1, 1, 1), (35634, 2, 2, 2), (35638, 3, 3, 3), (35643, 4, 4, 4), (35641, 5, 5, 5), (35640, 6, 6, 6),
    (35644, 7, 7, 7), (35639, 8, 8, 8), (35635, 9, 9, 9), (35636, 10, 10, 10), (35642, 11, 11, 11), (35637, 12, 12, 12), (35656, 13, 13, 13),
    (35657, 14, 14, 14), (35662, 15, 15, 15), (35668, 16, 16, 16), (35655, 17, 17, 17), (35631, 18, 18, 18), (35669, 19, 19, 19), (35672, 20, 38, 27),
    (35663, 21, 40, 29), (35651, 22, 22, 31), (35632, 23, 23, 33), (35666, 24, 24, 34), (35665, 25, 25, 35), (35659, 26, 26, 36), (35660, 27, 27, 37),
    (35650, 28, 28, 38), (35645, 29, 29, 39), (35670, 30, 30, 40), (35671, 31, 31, 41), (35667, 32, 32, 42), (35254, 33, 20, 20), (35256, 34, 21, 21),
    (35250, 35, 33, 22), (35255, 36, 34, 23), (35249, 37, 35, 24), (35261, 38, 36, 25), (35257, 39, 37, 26), (35252, 40, 39, 28), (35251, 41, 41, 30),
    (35264, 42, 42, 32), (35262, 43, 43, 43), (35259, 44, 44, 44), (1900000350, 45, 45, 45), (35273, 46, 46, 46), (35246, 47, 47, 47), (35263, 48, 48, 48),
    (35253, 49, 49, 49), (34996, 50, 50, 50), (34999, 51, 51, 51), (35000, 52, 52, 52), (34997, 53, 53, 53), (34998, 54, 54, 54), (34995, 55, 55, 55);

-- slot is the place on the page, the other numbers count only Habbo's offers.
CREATE TEMPORARY TABLE wired_page_206 (
    page_id INT NOT NULL,
    offer_id INT NOT NULL,
    position INT NOT NULL,
    slot INT NOT NULL,
    ours TINYINT NOT NULL,
    current_place INT NOT NULL,
    right_place INT NOT NULL,
    mixed_1 INT NOT NULL,
    mixed_2 INT NOT NULL,
    PRIMARY KEY (page_id, offer_id)
) ENGINE=MEMORY;
INSERT INTO wired_page_206 (page_id, offer_id, position, slot, ours, current_place, right_place, mixed_1, mixed_2)
SELECT po.page_id, po.offer_id, po.position,
    ROW_NUMBER() OVER (PARTITION BY po.page_id ORDER BY po.position, po.offer_id) - 1,
    w.offer_id IS NOT NULL,
    ROW_NUMBER() OVER (PARTITION BY po.page_id, w.offer_id IS NOT NULL ORDER BY po.position, po.offer_id),
    ROW_NUMBER() OVER (PARTITION BY po.page_id, w.offer_id IS NOT NULL ORDER BY w.place, po.position, po.offer_id),
    ROW_NUMBER() OVER (PARTITION BY po.page_id, w.offer_id IS NOT NULL ORDER BY w.mixed_1, po.position, po.offer_id),
    ROW_NUMBER() OVER (PARTITION BY po.page_id, w.offer_id IS NOT NULL ORDER BY w.mixed_2, po.position, po.offer_id)
FROM catalog_page_offers po
JOIN catalog_pages p ON p.id = po.page_id AND p.link = 'wired_new'
LEFT JOIN wired_new_206 w ON w.offer_id = po.offer_id;

CREATE TEMPORARY TABLE wired_mixed_206 (page_id INT NOT NULL PRIMARY KEY) ENGINE=MEMORY;
INSERT INTO wired_mixed_206 (page_id)
SELECT page_id FROM wired_page_206 WHERE ours = 1
GROUP BY page_id
HAVING COUNT(*) > COUNT(DISTINCT position) AND (SUM(current_place <> mixed_1) = 0 OR SUM(current_place <> mixed_2) = 0);

UPDATE catalog_page_offers po
JOIN wired_mixed_206 m ON m.page_id = po.page_id
JOIN wired_page_206 o ON o.page_id = po.page_id AND o.offer_id = po.offer_id
JOIN wired_page_206 s ON s.page_id = o.page_id AND s.ours = o.ours AND s.current_place = o.right_place
SET po.position = s.slot;

DROP TEMPORARY TABLE wired_mixed_206;
DROP TEMPORARY TABLE wired_page_206;
DROP TEMPORARY TABLE wired_new_206;

COMMIT;
