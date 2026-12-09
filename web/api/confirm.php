<?php
/** GET /api/confirm.php?t=token — activate a pending subscription, then bounce home. */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

$token = (string) ($_GET['t'] ?? '');
$base = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$bad = strlen($token) !== 32 || !ctype_xdigit($token);

$email = null;
if (!$bad) {
    $pdo = db();
    $st = $pdo->prepare('SELECT id, email, status FROM subscribers WHERE token = ?');
    $st->execute([$token]);
    $row = $st->fetch();
    if ($row) {
        $email = $row['email'];
        if ($row['status'] !== 'confirmed') {
            $pdo->prepare('UPDATE subscribers SET status = "confirmed", confirmed_at = ? WHERE id = ?')
                ->execute([gmdate('c'), $row['id']]);
            // welcome mail (best effort)
            $lang = 'en';
            $g = $pdo->prepare('SELECT lang FROM subscribers WHERE id = ?');
            $g->execute([$row['id']]);
            $lang = lang_ok($g->fetchColumn() ?: 'en');
            $unsubUrl = $base . '/api/unsubscribe.php?t=' . $token;
            $t = mail_texts($lang);
            $html = mail_wrap($t['welcome_subject'], '<p>' . $t['welcome_body'] . '</p>');
            smtp_mail($email, $t['welcome_subject'], $html, $t['welcome_body'], $unsubUrl);
        }
    }
}

if ($email !== null) {
    header('Location: ' . $base . '/contact.html?ok=subscribe');
} else {
    header('Location: ' . $base . '/contact.html?ok=badlink');
}
exit;
