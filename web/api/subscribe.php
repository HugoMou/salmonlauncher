<?php
/** POST /api/subscribe.php {email, lang} — double opt-in subscription. */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

$in = body_json();
$ip = client_ip();

// honeypot: real visitors never fill this
if (trim((string) ($in['website'] ?? '')) !== '') {
    json_out(['ok' => true]); // pretend success
}

$email = strtolower(trim((string) ($in['email'] ?? '')));
if (!filter_var($email, FILTER_VALIDATE_EMAIL) || strlen($email) > 254) {
    json_out(['ok' => false, 'error' => 'invalid email'], 422);
}
if (!rate_ok($ip)) {
    json_out(['ok' => false, 'error' => 'rate limited, try again later'], 429);
}

$lang = lang_ok($in['lang'] ?? null);
$pdo = db();
$token = bin2hex(random_bytes(16));
$now = gmdate('c');

$st = $pdo->prepare('SELECT id, status, lang, token FROM subscribers WHERE email = ?');
$st->execute([$email]);
$row = $st->fetch();

if ($row && $row['status'] === 'confirmed') {
    json_out(['ok' => true, 'state' => 'already']);
}
if ($row) {
    $token = $row['token'];
    $pdo->prepare('UPDATE subscribers SET lang = ?, created_at = ?, ip = ? WHERE id = ?')
        ->execute([$lang, $now, $ip, $row['id']]);
} else {
    $pdo->prepare('INSERT INTO subscribers(email, lang, status, token, created_at, ip) VALUES(?,?,?,?,?,?)')
        ->execute([$email, $lang, 'pending', $token, $now, $ip]);
}

$base = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$confirmUrl = $base . '/api/confirm.php?t=' . $token;
$unsubUrl = $base . '/api/unsubscribe.php?t=' . $token;
$t = mail_texts($lang);

$html = mail_wrap($t['confirm_title'],
    '<p>' . htmlspecialchars($email) . '</p><p>' . $t['confirm_body'] . '</p>'
    . '<p style="margin:26px 0"><a href="' . $confirmUrl . '" style="background:#C93F2E;color:#fff;padding:11px 22px;border-radius:8px;text-decoration:none;font-weight:600">' . $t['confirm_btn'] . '</a></p>'
    . '<p style="color:#8A9099;font-size:12px">' . $t['unsub_line'] . '</p>');
$text = $t['confirm_body'] . "\n" . $confirmUrl . "\n\n" . $t['unsub_line'];

$smtpOn = !empty(load_config()['smtp_enabled']);
$log = [];
$sent = $smtpOn && smtp_mail($email, $t['confirm_title'], $html, $text, $unsubUrl, $log);
if ($smtpOn && !$sent) {
    error_log('subscribe mail failed: ' . implode(' | ', array_slice($log, -4)));
    json_out(['ok' => false, 'error' => 'mail delivery failed, please write to us directly'], 502);
}
if (!$smtpOn) {
    // No outbound mail on this host: confirm the address directly instead of
    // double opt-in. State machine stays intact for when SMTP comes back.
    if ($row) {
        $pdo->prepare('UPDATE subscribers SET status = "confirmed", confirmed_at = ? WHERE id = ?')
            ->execute([$now, $row['id']]);
    } else {
        $pdo->prepare('UPDATE subscribers SET status = "confirmed", confirmed_at = ? WHERE email = ?')
            ->execute([$now, $email]);
    }
    json_out(['ok' => true, 'state' => 'confirmed']);
}
json_out(['ok' => true, 'state' => $row ? 'resent' : 'pending']);
