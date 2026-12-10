<?php
/**
 * /api/unsubscribe.php — one-click unsubscribe for the mailing list.
 *
 * Modes (token = 32 hex chars, e-mail column keeps its row):
 *   ?t=token          GET  → unsubscribe now (idempotent) and 302 to /unsubscribe.html?state=…
 *   ?t=token          POST → RFC 8058 one-click unsubscribe (List-Unsubscribe-Post), 204
 *   ?t=token&json=1   GET  → read-only probe: {ok, state: unsub|active|unknown, email: masked}
 *   ?t=token&do=1     GET  → perform the unsubscribe, return JSON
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
$base  = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$bad   = strlen($token) !== 32 || !ctype_xdigit($token);

/** Find the row by token and flip status to "unsub". Returns [state, email]. */
function unsub_by_token(string $token): array
{
    $pdo = db();
    $st = $pdo->prepare('SELECT id, email, status FROM subscribers WHERE token = ?');
    $st->execute([$token]);
    $row = $st->fetch();
    if (!$row) {
        return ['unknown', null];
    }
    $email = (string) $row['email'];
    if ($row['status'] === 'unsub') {
        return ['already', $email];
    }
    $pdo->prepare('UPDATE subscribers SET status = "unsub" WHERE id = ?')
        ->execute([$row['id']]);
    return ['done', $email];
}

// read-only probe for the landing page
if (isset($_GET['json'])) {
    header('Content-Type: application/json; charset=utf-8');
    $state = 'unknown';
    $email = null;
    if (!$bad) {
        $st = db()->prepare('SELECT email, status FROM subscribers WHERE token = ?');
        $st->execute([$token]);
        if ($r = $st->fetch()) {
            $email = (string) $r['email'];
            $state = $r['status'] === 'unsub' ? 'unsub' : 'active';
        }
    }
    echo json_encode([
        'ok'    => $email !== null,
        'state' => $state,
        'email' => $email !== null ? mask_email($email) : null,
    ]);
    exit;
}

// landing-page confirm button
if (isset($_GET['do'])) {
    header('Content-Type: application/json; charset=utf-8');
    if ($bad) {
        echo json_encode(['ok' => false, 'state' => 'unknown']);
        exit;
    }
    $r = unsub_by_token($token);
    echo json_encode(['ok' => $r[1] !== null, 'state' => $r[0]]);
    exit;
}

// RFC 8058 one-click unsubscribe (mail clients POST this header URL)
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    if ($bad) {
        http_response_code(404);
        exit;
    }
    unsub_by_token($token);
    http_response_code(204);
    exit;
}

// plain link from a mail footer: unsubscribe, then show the landing page
if ($bad) {
    http_response_code(404);
    header('Content-Type: text/plain; charset=utf-8');
    echo 'invalid token';
    exit;
}
$r = unsub_by_token($token);
header('Location: ' . $base . '/unsubscribe.html?state=' . $r[0] . '&t=' . $token);
exit;
