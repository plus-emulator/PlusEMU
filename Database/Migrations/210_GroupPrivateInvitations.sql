-- The group setting "Allow admins to invite users when the group is private". Off for every group. Idempotent.
ALTER TABLE `groups` ADD COLUMN IF NOT EXISTS allow_private_invitations TINYINT(1) NOT NULL DEFAULT 0 AFTER admindeco;
