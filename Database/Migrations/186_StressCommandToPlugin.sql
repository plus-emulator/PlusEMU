-- :stress moved to the stress plugin. Whoever had command.stress gets stress.spawn, and stress.any_room too
-- when their role may own any room. Idempotent.

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'stress.spawn' FROM role_permissions WHERE permission_key = 'command.stress';

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT stress.role_id, 'stress.any_room' FROM role_permissions AS stress
JOIN role_permissions AS any_room ON any_room.role_id = stress.role_id AND any_room.permission_key = 'room.owner.any'
WHERE stress.permission_key = 'command.stress';

INSERT IGNORE INTO user_permissions (user_id, permission_key, effect, granted_by, reason, expires_at, created_at)
SELECT user_id, 'stress.spawn', effect, granted_by, reason, expires_at, created_at FROM user_permissions WHERE permission_key = 'command.stress';

DELETE FROM role_permissions WHERE permission_key = 'command.stress';
DELETE FROM user_permissions WHERE permission_key = 'command.stress';
DELETE FROM acl_permissions WHERE `key` = 'command.stress';
