-- The chat command :plugins lists the plugins and stops or restarts one. Only the role with slug 'owner' gets it. Idempotent.

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT id, 'command.plugins' FROM roles WHERE slug = 'owner';
