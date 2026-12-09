<?php
/** POST /api/contact.php {name, email, message, lang} — store + notify maintainer. */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

$in = body_json();
$ip = client_ip();

if (trim((string) ($in['website'] ?? '')) !== '') {
    json_out(['ok' => true]); // honeypot
}

$email = strtolower(trim((string) ($in['email'] ?? '')));
$message = trim((string) ($in['message'] ?? ''));
$name = trim((string) ($in['name'] ?? ''));
$lang = lang_ok($in['lang'] ?? null);

if (!filter_var($email, FILTER_VALIDATE_EMAIL)) {
    json_out(['ok' => false, 'error' => 'invalid email'], 422);
}
if ($message === '' || mb_strlen($message) > 5000 || mb_strlen($name) > 100) {
    json_out(['ok' => false, 'error' => 'invalid message'], 422);
}
if (!rate_ok($ip)) {
    json_out(['ok' => false, 'error' => 'rate limited, try again later'], 429);
}

$pdo = db();
$pdo->prepare('INSERT INTO messages(name, email, body, lang, created_at, ip) VALUES(?,?,?,?,?,?)')
    ->execute([$name !== '' ? $name : null, $email, $message, $lang, gmdate('c'), $ip]);

// notify the maintainer mailbox (same address that receives form mail)
$adminTo = (string) (load_config()['smtp_user'] ?? '');
if ($adminTo !== '') {
    $subject = '[SalmonLauncher] 新的联系消息 / New contact message';
    $safe = function (string $s): string { return htmlspecialchars($s, ENT_QUOTES, 'UTF-8'); };
    $html = mail_wrap($subject,
        '<p><b>' . $safe($name !== '' ? $name : '—') . '</b> &lt;' . $safe($email) . '&gt; · ' . $safe($lang) . ' · ' . $safe($ip) . '</p>'
        . '<pre style="white-space:pre-wrap;font:inherit;margin:14px 0 0">' . $safe($message) . '</pre>');
    $text = ($name !== '' ? $name . ' ' : '') . '<' . $email . '> (' . $lang . ", ip " . $ip . ")\n\n" . $message;
    $log = [];
    if (!smtp_mail($adminTo, $subject, $html, $text, null, $log)) {
        error_log('contact notify failed: ' . implode(' | ', array_slice($log, -4)));
        // message is stored either way; the admin panel still shows it
    }
}

json_out(['ok' => true]);
