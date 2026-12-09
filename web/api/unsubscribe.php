<?php
/** GET /api/unsubscribe.php?t=token — one-click unsubscribe, then bounce home. */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

$token = (string) ($_GET['t'] ?? '');
$base = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$ok = false;

if (strlen($token) === 32 && ctype_xdigit($token)) {
    $pdo = db();
    $st = $pdo->prepare('UPDATE subscribers SET status = "unsub" WHERE token = ?');
    $st->execute([$token]);
    $ok = $st->rowCount() > 0;
}

header('Location: ' . $base . '/contact.html?ok=' . ($ok ? 'unsubscribe' : 'badlink'));
exit;
