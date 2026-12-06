-- A quest belongs to a chain inside its campaign. Classic campaigns have one chain called MAIN_CHAIN, just like Habbo.
-- sort_order is the campaign's place in the quests list. Idempotent.
ALTER TABLE `quests`
    ADD COLUMN IF NOT EXISTS `chain_code` varchar(32) NOT NULL DEFAULT 'MAIN_CHAIN' AFTER `action`,
    ADD COLUMN IF NOT EXISTS `sort_order` int(11) NOT NULL DEFAULT 1 AFTER `chain_code`;
