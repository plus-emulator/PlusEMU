-- :makepublic and :removepublic add or remove Public tab rooms; whoever may pick rooms may use them.
INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'command.makepublic' FROM role_permissions WHERE permission_key = 'navigator.staff_pick';

INSERT IGNORE INTO role_permissions (role_id, permission_key)
SELECT role_id, 'command.removepublic' FROM role_permissions WHERE permission_key = 'navigator.staff_pick';
