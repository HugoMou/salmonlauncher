<?php
/**
 * Notify confirmed subscribers about a new release.
 *   CLI:   php notify-release.php <tag>
 *   HTTP:  GET notify-release.php?tag=v2.0.18&k=<admin_token>
 * Idempotent: each tag is announced at most once (state file in private dir).
 * Reads release metadata from <web-root>/assets/data/releases.json.
 */
declare(strict_types=1);
require __DIR__ . '/bootstrap.php';

$isCli = PHP_SAPI === 'cli';

// Manual broadcast: php notify-release.php --notice "标题" "正文（可多行）"
if ($isCli && ($argv[1] ?? '') === '--notice') {
    $title = trim((string) ($argv[2] ?? ''));
    $body = trim((string) ($argv[3] ?? ''));
    if ($title === '' || $body === '') {
        fwrite(STDERR, "usage: php notify-release.php --notice \"标题\" \"正文\"\n");
        exit(1);
    }
    if (mb_strlen($title) > 120 || mb_strlen($body) > 4000) {
        fwrite(STDERR, "notice too long (title<=120, body<=4000)\n");
        exit(1);
    }
    [$sent, $fail] = notice_mail_all($title, $body);
    echo "notice sent={$sent} fail={$fail}\n";
    exit(0);
}

$tag = '';
if ($isCli) {
    $tag = (string) ($argv[1] ?? '');
} else {
    $cfg = load_config();
    if (!hash_equals((string) ($cfg['admin_token'] ?? ''), (string) ($_GET['k'] ?? ''))) {
        json_out(['ok' => false, 'error' => 'forbidden'], 403);
    }
    $tag = (string) ($_GET['tag'] ?? '');
}
if ($tag === '' || !preg_match('/^[A-Za-z0-9._\-]{1,40}$/', $tag)) {
    json_out(['ok' => false, 'error' => 'missing tag'], $isCli ? 1 : 422);
}

// load releases.json from the web root (this file lives in <root>/api)
$root = dirname(__DIR__);
$rel = json_decode((string) @file_get_contents($root . '/assets/data/releases.json'), true);
$rel = $rel['releases'] ?? [];
$relMeta = null;
foreach ($rel as $r) {
    if (($r['tag'] ?? '') === $tag) { $relMeta = $r; break; }
}
$cfgBase = (string) (load_config()['site_base'] ?? 'https://sl.hugomou.com');
$dlPage = $cfgBase . '/download.html';

// state bookkeeping
$state = ['notified' => []];
if (is_file(NOTIFY_STATE)) {
    $state = json_decode((string) file_get_contents(NOTIFY_STATE), true) ?: ['notified' => []];
}
if (isset($state['notified'][$tag])) {
    $isCli ? exit(0) : json_out(['ok' => true, 'state' => 'already']);
}

$version = ltrim($tag, 'vsl-');           // v2.0.17 / sl-2.0.20 → 2.0.17 / 2.0.20
$pre = !empty($relMeta['pre']);
$date = (string) ($relMeta['date'] ?? gmdate('Y-m-d'));

// build asset lines per channel (desktop exe/zip + android apk when present)
$assets = [];
foreach ((array) ($relMeta['assets'] ?? []) as $a) {
    $n = (string) ($a['name'] ?? '');
    if ($n === '') continue;
    $assets[] = '· ' . $n . ($pre ? '' : '');
}
$assetText = implode("\n", $assets);
$assetHtml = implode('<br>', array_map(
    fn($l) => '<span style="font-family:monospace;font-size:13px">' . htmlspecialchars($l, ENT_QUOTES, 'UTF-8') . '</span>',
    $assets
));

$pdo = db();
$rows = $pdo->query('SELECT email, lang, token FROM subscribers WHERE status = "confirmed"')->fetchAll();
$sent = 0; $fail = 0;

foreach ($rows as $row) {
    $t = mail_texts(lang_ok($row['lang']));
    $subject = sprintf($t['release_subject'], ($pre ? 'Preview ' : '') . $version);
    $unsubUrl = $cfgBase . '/api/unsubscribe.php?t=' . $row['token'];
    $inner = '<p>' . $t['release_intro'] . '</p>'
        . '<p><b>' . htmlspecialchars($tag, ENT_QUOTES, 'UTF-8') . '</b> · ' . htmlspecialchars($date, ENT_QUOTES, 'UTF-8')
        . ($pre ? ' · <span style="color:#B07A1E">Preview</span>' : '') . '</p>'
        . ($assetHtml !== '' ? '<p>' . $assetHtml . '</p>' : '')
        . '<p style="margin:24px 0"><a href="' . $dlPage . '" style="background:#C93F2E;color:#fff;padding:11px 22px;border-radius:8px;text-decoration:none;font-weight:600">'
        . sprintf($t['release_btn'], $version) . '</a></p>'
        . '<p style="color:#8A9099;font-size:12px">' . $t['unsub_line'] . '</p>';
    $text = sprintf($t['release_subject'], $version) . "\n" . $t['release_intro'] . "\n\n" . $tag . ' · ' . $date . "\n" . $assetText . "\n\n" . $dlPage . "\n\n" . $t['unsub_line'];
    $log = [];
    if (smtp_mail((string) $row['email'], $subject, $inner, $text, $unsubUrl, $log)) {
        $sent++;
        $pdo->prepare('UPDATE subscribers SET last_sent = ? WHERE email = ?')->execute([$tag, $row['email']]);
    } else {
        $fail++;
        error_log('release notify to ' . $row['email'] . ' failed: ' . implode(' | ', array_slice($log, -3)));
    }
    usleep(300000); // stay friendly to 163 SMTP rate limits
}

// Only mark the tag as announced when something actually went out, or when
// there was nobody to notify. Otherwise leave it unannounced so the next run
// can retry (e.g. after SMTP access is restored).
if ($sent > 0 || count($rows) === 0) {
    $state['notified'][$tag] = gmdate('c');
}
$state['last'] = ['tag' => $tag, 'sent' => $sent, 'fail' => $fail];
@file_put_contents(NOTIFY_STATE, json_encode($state, JSON_PRETTY_PRINT | JSON_UNESCAPED_UNICODE));

if ($isCli) {
    echo "notified tag={$tag} sent={$sent} fail={$fail}\n";
    exit(0);
}
json_out(['ok' => true, 'tag' => $tag, 'sent' => $sent, 'fail' => $fail]);
