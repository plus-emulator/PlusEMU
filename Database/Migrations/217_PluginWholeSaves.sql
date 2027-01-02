-- The number of the last event whose save was stored with every row. last_event also counts a save that left out a row.
-- It starts at 0, because nothing says which of the saves before this were whole.
-- Idempotent.

ALTER TABLE `plugin_storage_state` ADD COLUMN IF NOT EXISTS `whole_event` bigint(20) unsigned NOT NULL DEFAULT 0;
