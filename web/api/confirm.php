<?php
/**
 * GET /api/confirm.php — subscription e-mail verification endpoint.
 *
 * Modes:
 *   ?t=token&peek=1  → read-only probe: {ok, state: pending|confirmed|unknown, email: masked}
 *   ?t=token&json=1  → perform the confirmation (idempotent), return JSON, no redirect
 *   ?t=token         → legacy behaviour: confirm + 302 (old confirmation mails)
 */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

/** Mask an e-mail for display: s***n@domain */
function mask_email(string $e): string
{
    $at = strpos($e, '@');
    if ($at === false || $at === 0) {
        return '***';
    }
    $local = $e[0] . '***' . ($at > 1 ? $e[$at - 1] : '');
    return $local . substr($e, $at);
}

$token = (string) ($_GET['t'] ?? '');
$peek  = isset($_GET['peek']);
$json  = $peek || isset($_GET['json']);
$base  = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$bad   = strlen($token) !== 32 || !ctype_xdigit($token);

$state = 'unknown';
$email = null;

if (!$bad) {
    $pdo = db();
    $st = $pdo->prepare('SELECT id, email, status FROM subscribers WHERE token = ?');
    $st->execute([$token]);
    if ($row = $st->fetch()) {
        $email = (string) $row['email'];
        $state = $row['status'] === 'confirmed' ? 'confirmed' : 'pending';

        if (!$peek && $row['status'] !== 'confirmed') {
            $pdo->prepare('UPDATE subscribers SET status = "confirmed", confirmed_at = ? WHERE id = ?')
                ->execute([gmdate('c'), $row['id']]);
            $state = 'confirmed';
            // welcome mail (best effort)
            $g = $pdo->prepare('SELECT lang FROM subscribers WHERE id = ?');
            $g->execute([$row['id']]);
            $lang = lang_ok((string) ($g->fetchColumn() ?: 'en'));
            $unsubUrl = $base . '/api/unsubscribe.php?t=' . $token;
            $t = mail_texts($lang);
            $html = mail_wrap($t['welcome_subject'], '<p>' . $t['welcome_body'] . '</p>',
                $unsubUrl, $t['unsub_line'], $t['unsub_link']);
            smtp_mail($email, $t['welcome_subject'], $html, $t['welcome_body'], $unsubUrl);
        }
    }
}

if ($json) {
    header('Content-Type: application/json; charset=utf-8');
    echo json_encode([
        'ok'    => $email !== null,
        'state' => $state,
        'email' => $email !== null ? mask_email($email) : null,
    ]);
    exit;
}

if ($email !== null) {
    header('Location: ' . $base . '/contact.html?ok=subscribe');
} else {
    header('Location: ' . $base . '/contact.html?ok=badlink');
}
exit;
