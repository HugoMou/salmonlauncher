<?php
/**
 * SalmonLauncher site API — shared bootstrap.
 *
 * Private state lives OUTSIDE the web root (/www/sl-private) so that
 * rsync-based deploys can never touch credentials or the database.
 *   /www/sl-private/config.json   — SMTP credentials, admin token, knobs
 *   /www/sl-private/data.sqlite   — subscribers, messages, rate limits
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

declare(strict_types=1);

const PRIVATE_DIR = '/www/sl-private';
const CONFIG_FILE = PRIVATE_DIR . '/config.json';
const DB_FILE = PRIVATE_DIR . '/data.sqlite';
const NOTIFY_STATE = PRIVATE_DIR . '/notify-state.json';

function load_config(): array {
    static $cfg = null;
    if ($cfg !== null) return $cfg;
    if (!is_file(CONFIG_FILE)) {
        http_response_code(500);
        header('Content-Type: application/json; charset=utf-8');
        echo json_encode(['ok' => false, 'error' => 'backend not configured']);
        exit;
    }
    $cfg = json_decode((string) file_get_contents(CONFIG_FILE), true) ?: [];
    return $cfg;
}

function db(): PDO {
    static $pdo = null;
    if ($pdo !== null) return $pdo;
    if (!is_dir(PRIVATE_DIR)) @mkdir(PRIVATE_DIR, 0700, true);
    $pdo = new PDO('sqlite:' . DB_FILE, null, null, [
        PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
        PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC,
    ]);
    $pdo->exec('PRAGMA journal_mode=WAL');
    $pdo->exec('CREATE TABLE IF NOT EXISTS subscribers (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        email TEXT UNIQUE NOT NULL,
        lang TEXT NOT NULL DEFAULT "en",
        status TEXT NOT NULL DEFAULT "pending",
        token TEXT NOT NULL,
        created_at TEXT NOT NULL,
        confirmed_at TEXT,
        ip TEXT,
        last_sent TEXT
    )');
    $pdo->exec('CREATE TABLE IF NOT EXISTS messages (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        name TEXT, email TEXT NOT NULL, body TEXT NOT NULL,
        lang TEXT, created_at TEXT NOT NULL, ip TEXT,
        read INTEGER NOT NULL DEFAULT 0
    )');
    $pdo->exec('CREATE TABLE IF NOT EXISTS rate (
        ip TEXT NOT NULL, ts INTEGER NOT NULL
    )');
    $pdo->exec('CREATE INDEX IF NOT EXISTS idx_rate ON rate(ip, ts)');
    return $pdo;
}

/** Sliding-window rate limit per IP. Returns true when allowed. */
function rate_ok(string $ip, int $limit = 8, int $window = 3600): bool {
    $pdo = db();
    $cut = time() - $window;
    $pdo->prepare('DELETE FROM rate WHERE ts < ?')->execute([$cut]);
    $st = $pdo->prepare('SELECT COUNT(*) FROM rate WHERE ip = ? AND ts > ?');
    $st->execute([$ip, $cut]);
    if ((int) $st->fetchColumn() >= $limit) return false;
    $pdo->prepare('INSERT INTO rate(ip, ts) VALUES(?, ?)')->execute([$ip, time()]);
    return true;
}

function client_ip(): string {
    $ip = $_SERVER['REMOTE_ADDR'] ?? '0.0.0.0';
    // Behind CDN/proxy prefer the first public X-Forwarded-For hop.
    $xff = $_SERVER['HTTP_X_FORWARDED_FOR'] ?? '';
    if ($xff !== '') {
        foreach (explode(',', $xff) as $hop) {
            $hop = trim($hop);
            if ($hop !== '' && !str_starts_with($hop, '10.') && !str_starts_with($hop, '127.')) { $ip = $hop; break; }
        }
    }
    return substr($ip, 0, 64);
}

function json_out(array $data, int $code = 200): void {
    http_response_code($code);
    header('Content-Type: application/json; charset=utf-8');
    header('X-Content-Type-Options: nosniff');
    echo json_encode($data, JSON_UNESCAPED_UNICODE);
    exit;
}

function body_json(): array {
    $raw = file_get_contents('php://input');
    if ($raw === '' || $raw === false) return $_POST;
    $j = json_decode($raw, true);
    return is_array($j) ? $j : $_POST;
}

function lang_ok(?string $lang): string {
    return in_array($lang, ['en', 'zh', 'zh-hant', 'ja'], true) ? $lang : 'en';
}

/* ---------------------------------------------------------------- SMTP --- */

/**
 * Minimal SMTP over implicit TLS (smtp.163.com:465) with AUTH LOGIN.
 * $to is a list of recipient addresses (one mail per call).
 */
function smtp_mail(string $to, string $subject, string $html, string $text, ?string $listUnsub = null, array &$log = []): bool {
    $cfg = load_config();
    // Outbound SMTP is optional: hosts without a working outbound path (cloud
    // providers blocking port 25, mailers rejecting datacenter IPs) set
    // "smtp_enabled": false and the API stores everything locally instead.
    if (empty($cfg['smtp_enabled'])) { $log[] = 'smtp disabled by config'; return false; }
    $user = (string) ($cfg['smtp_user'] ?? '');
    $pass = (string) ($cfg['smtp_pass'] ?? '');
    if ($user === '' || $pass === '') return false;

    // 163's SMTP pool is not homogeneous: some sessions are dropped right
    // after the banner. A hostname connect retries until it lands on a good
    // node — measured 6/6 success with up-to-3 retries.
    $host = (string) ($cfg['smtp_host'] ?? 'smtp.163.com');
    for ($i = 0; $i < 3; $i++) {
        $attempt = [];
        if (smtp_send_via($host, $user, $pass, $to, $subject, $html, $text, $listUnsub, $attempt, $cfg)) {
            return true;
        }
        $log[] = "attempt " . ($i + 1) . ": " . implode(' | ', array_slice($attempt, -3));
        sleep(1);
    }
    return false;
}

function smtp_send_via(string $host, string $user, string $pass, string $to, string $subject,
                       string $html, string $text, ?string $listUnsub, array &$log, array $cfg): bool {
    $enc = function (string $s): string { return '=?UTF-8?B?' . base64_encode($s) . '?='; };

    $headers = [
        'From: ' . $enc((string) ($cfg['from_name'] ?? 'SalmonLauncher')) . ' <' . $user . '>',
        'To: <' . $to . '>',
        'Subject: ' . $enc($subject),
        'Date: ' . date('r'),
        'Message-ID: <' . bin2hex(random_bytes(12)) . '@sl.hugomou.com>',
        'MIME-Version: 1.0',
        'Content-Type: multipart/alternative; boundary="SLBOUNDARY2026"',
    ];
    if ($listUnsub !== null) {
        $headers[] = 'List-Unsubscribe: <' . $listUnsub . '>';
        $headers[] = 'List-Unsubscribe-Post: List-Unsubscribe=One-Click';
    }
    $body = "--SLBOUNDARY2026\r\nContent-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n"
          . chunk_split(base64_encode($text))
          . "--SLBOUNDARY2026\r\nContent-Type: text/html; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n"
          . chunk_split(base64_encode($html))
          . "\r\n--SLBOUNDARY2026--";
    $mime = implode("\r\n", $headers) . "\r\n\r\n" . $body;
    // curl performs the SMTP dialogue itself (EHLO/AUTH/DATA), which avoids
    // the PHP-stream TLS quirks seen against 163's frontend.
    $mimeStream = fopen('php://temp', 'r+');
    fwrite($mimeStream, $mime);
    rewind($mimeStream);

    $cx = curl_init();
    curl_setopt_array($cx, [
        CURLOPT_URL            => 'smtps://' . $host . ':465',
        CURLOPT_USERNAME       => $user,
        CURLOPT_PASSWORD       => $pass,
        CURLOPT_MAIL_FROM      => $user,
        CURLOPT_MAIL_RCPT      => [$to],
        CURLOPT_UPLOAD         => true,
        CURLOPT_READDATA       => $mimeStream,
        CURLOPT_INFILESIZE     => strlen($mime),
        CURLOPT_CONNECTTIMEOUT => 15,
        CURLOPT_TIMEOUT        => 90,
        CURLOPT_SSL_VERIFYPEER => true,
        CURLOPT_SSL_VERIFYHOST => 2,
    ]);
    $ok = curl_exec($cx) !== false;
    if (!$ok) {
        $log[] = 'curl: ' . curl_errno($cx) . ' ' . curl_error($cx);
    } else {
        $log[] = 'curl: sent';
    }
    curl_close($cx);
    fclose($mimeStream);
    return $ok;
}


/**
 * Send a plain announcement (major notice) to every confirmed subscriber.
 * Body is admin-authored text (shown as-is, nl2br); the shell/greeting uses
 * the subscriber's own language. Returns [sent, fail].
 */
function notice_mail_all(string $title, string $bodyText, array &$log = [],
                         string $btnUrl = '', string $btnLabel = ''): array {
    $cfg = load_config();
    $base = rtrim((string) ($cfg['site_base'] ?? ''), '/');
    $pdo = db();
    $rows = $pdo->query('SELECT email, lang, token FROM subscribers WHERE status = "confirmed"')->fetchAll(PDO::FETCH_ASSOC);
    $sent = 0; $fail = 0;
    foreach ($rows as $r) {
        $t = mail_texts(lang_ok($r['lang']));
        $unsub = $base . '/api/unsubscribe.php?t=' . $r['token'];
        $inner = '<p>' . $t['notice_intro'] . '</p>'
               . '<p>' . nl2br(htmlspecialchars($bodyText, ENT_QUOTES, 'UTF-8')) . '</p>'
               . ($btnUrl !== '' ? mail_btn($btnUrl, $btnLabel !== '' ? $btnLabel : $btnUrl) : '');
        $html = mail_wrap($title, $inner, $unsub, $t['unsub_line'], $t['unsub_link']);
        $text = $title . "\n\n" . $bodyText . "\n\n" . $t['unsub_line']
              . ($btnUrl !== '' ? "\n" . $btnUrl : '');
        $l = [];
        if (smtp_mail((string) $r['email'], $title, $html, $text, $unsub, $l)) {
            $sent++;
            $pdo->prepare('UPDATE subscribers SET last_sent = ? WHERE email = ?')->execute(['notice', $r['email']]);
        } else {
            $fail++;
            $log[] = $r['email'] . ': ' . implode(' | ', array_slice($l, -2));
        }
        usleep(500000); // 163 SMTP rate limit friendliness
    }
    return [$sent, $fail];
}

/* ------------------------------------------------------- mail templates --- */

/** Uniform primary button used by every mail. */
function mail_btn(string $url, string $label, string $color = '#C93F2E'): string {
    $safe = htmlspecialchars($url, ENT_QUOTES, 'UTF-8');
    $lab  = htmlspecialchars($label, ENT_QUOTES, 'UTF-8');
    return '<table role="presentation" cellpadding="0" cellspacing="0" style="margin:24px 0">'
         . '<tr><td bgcolor="' . $color . '" style="border-radius:8px">'
         . '<a href="' . $safe . '" style="display:inline-block;padding:11px 22px;border-radius:8px;'
         . 'background:' . $color . ';color:#fff;text-decoration:none;font-weight:600">' . $lab . '</a>'
         . '</td></tr></table>';
}

/**
 * The single mail shell every message shares: brand band, title, body,
 * and a footer that always carries the working unsubscribe link.
 * $unsubUrl = the per-recipient unsubscribe link (null for admin notices),
 * $unsubLine = localised "why am I getting this" sentence,
 * $unsubLabel = localised link label ("Unsubscribe"/"退订").
 */
function mail_wrap(string $title, string $htmlInner, ?string $unsubUrl = null,
                   ?string $unsubLine = null, string $unsubLabel = 'Unsubscribe'): string {
    $t = htmlspecialchars($title, ENT_QUOTES, 'UTF-8');
    // Header: white bar with the wordmark top-left (NVIDIA-style letterhead),
    // closed by a thin salmon rule.
    $logo = 'https://sl.hugomou.com/assets/img/logo.png';
    $head = '<div style="background:#FFFFFF;padding:16px 28px;border-bottom:3px solid #C93F2E">'
          . '<table role="presentation" cellpadding="0" cellspacing="0"><tr>'
          . '<td style="vertical-align:middle;padding-right:9px"><img src="' . $logo . '" width="24" height="24" alt="SalmonLauncher logo" style="display:block;border:0"></td>'
          . '<td style="vertical-align:middle"><span style="font-size:13px;letter-spacing:2px;font-weight:800;color:#171A1F">'
          . 'SALMON<span style="color:#C93F2E">LAUNCHER</span></span></td>'
          . '</tr></table></div>';
    // Hero band: announcement subject in large type on the salmon brand color.
    $hero = '<div style="background:#C93F2E;padding:36px 28px">'
          . '<div style="color:#FFFFFF;font-size:25px;font-weight:800;line-height:1.3;'
          . 'letter-spacing:.2px">' . $t . '</div></div>';
    $foot = '<b style="color:#171A1F">SalmonLauncher</b> · <a href="https://sl.hugomou.com" style="color:#8A9099;text-decoration:none">sl.hugomou.com</a>';
    if ($unsubUrl !== null) {
        $foot .= ' · <a href="' . htmlspecialchars($unsubUrl, ENT_QUOTES, 'UTF-8')
              . '" style="color:#8A9099">' . htmlspecialchars($unsubLabel, ENT_QUOTES, 'UTF-8') . '</a>';
    }
    $line = $unsubLine !== null ? '<p style="margin:0 0 8px">' . htmlspecialchars($unsubLine, ENT_QUOTES, 'UTF-8') . '</p>' : '';
    $legal = '<p style="margin:0">&copy; ' . date('Y') . ' Hugo Mou. Not affiliated with Mojang Studios or Microsoft.'
           . '<br>Minecraft is a trademark of Mojang Studios.</p>';
    // Footer: light warm-grey legal block, quiet grey type.
    $footBlock = '<div style="background:#FAFAF7;border-top:1px solid #E4E6EA;padding:18px 28px 14px;'
               . 'color:#8A9099;font-size:12px;line-height:1.6">'
               . '<p style="margin:0 0 8px">' . $foot . '</p>' . $line . $legal . '</div>';
    // Outer grey mat + white content card, square corners like a news bulletin.
    return '<div style="background:#F2F1EC;padding:28px 12px">'
         . '<div style="font-family:-apple-system,Segoe UI,Noto Sans SC,sans-serif;max-width:600px;margin:0 auto;background:#FFFFFF">'
         . $head . $hero
         . '<div style="padding:30px 28px;color:#171A1F;line-height:1.75">' . $htmlInner . '</div>'
         . $footBlock
         . '</div></div>';
}

/** Localised strings for every mail we send. $t['confirm_url'] etc. already substituted. */
function mail_texts(string $lang): array {
    $L = [
        'en' => [
            'confirm_title' => 'Confirm your subscription — SalmonLauncher',
            'confirm_body' => 'Tap the button below to confirm your subscription. We will only mail you when a new version is released.',
            'confirm_btn' => 'Confirm subscription',
            'welcome_subject' => 'Subscription confirmed — SalmonLauncher',
            'welcome_body' => 'You are on the list. Next time SalmonLauncher ships a new version, you will get one short notice with the highlights and download links.',
            'release_subject' => 'SalmonLauncher %s is out',
            'release_intro' => 'A new version just landed. Highlights and download links below.',
            'release_btn' => 'Download %s',
            'contact_notify_subject' => '[SalmonLauncher] New contact message',
            'unsub_line' => 'You are receiving this because you subscribed at sl.hugomou.com/contact.html.',
        'notice_intro' => 'Here is an important notice from SalmonLauncher:',
            'unsub_link' => 'Unsubscribe',
            'footer_contact' => 'Reply to this mail or write to ',
        ],
        'zh' => [
            'confirm_title' => '确认订阅 — SalmonLauncher',
            'confirm_body' => '点击下面的按钮完成订阅确认。之后只有新版本发布时才会给你发邮件。',
            'confirm_btn' => '确认订阅',
            'welcome_subject' => '订阅成功 — SalmonLauncher',
            'welcome_body' => '订阅已生效。下次 SalmonLauncher 发布新版本时，你会收到一封简短的通知（更新内容与下载链接）。',
            'release_subject' => 'SalmonLauncher %s 发布了',
            'release_intro' => '新版本已上线，更新内容与下载链接见下。',
            'release_btn' => '下载 %s',
            'contact_notify_subject' => '[SalmonLauncher] 新的联系消息',
            'unsub_line' => '收到这封邮件是因为你在 sl.hugomou.com/contact.html 订阅了更新。',
        'notice_intro' => '这是来自 SalmonLauncher 的重要通知：',
            'unsub_link' => '退订',
            'footer_contact' => '直接回复本邮件，或写信到 ',
        ],
        'zh-hant' => [
            'confirm_title' => '確認訂閱 — SalmonLauncher',
            'confirm_body' => '點擊下面的按鈕完成訂閱確認。之後只有新版本發布時才會給你發郵件。',
            'confirm_btn' => '確認訂閱',
            'welcome_subject' => '訂閱成功 — SalmonLauncher',
            'welcome_body' => '訂閱已生效。下次 SalmonLauncher 發布新版本時，你會收到一封簡短的通知（更新內容與下載連結）。',
            'release_subject' => 'SalmonLauncher %s 發布了',
            'release_intro' => '新版本已上線，更新內容與下載連結見下。',
            'release_btn' => '下載 %s',
            'contact_notify_subject' => '[SalmonLauncher] 新的聯繫消息',
            'unsub_line' => '收到這封郵件是因為你在 sl.hugomou.com/contact.html 訂閱了更新。',
        'notice_intro' => '這是來自 SalmonLauncher 的重要通知：',
            'unsub_link' => '退訂',
            'footer_contact' => '直接回覆本郵件，或寫信到 ',
        ],
        'ja' => [
            'confirm_title' => '購読の確認 — SalmonLauncher',
            'confirm_body' => '下のボタンから購読を確認してください。新バージョンのリリース時のみメールをお送りします。',
            'confirm_btn' => '購読を確認',
            'welcome_subject' => '購読が完了しました — SalmonLauncher',
            'welcome_body' => '購読ありがとうございます。次に新バージョンがリリースされたとき、更新内容とダウンロードリンクの短いお知らせをお送りします。',
            'release_subject' => 'SalmonLauncher %s がリリースされました',
            'release_intro' => '新バージョンが登場しました。更新内容とダウンロードリンクは下記のとおりです。',
            'release_btn' => '%s をダウンロード',
            'contact_notify_subject' => '[SalmonLauncher] 新しいお問い合わせ',
            'unsub_line' => 'このメールは sl.hugomou.com/contact.html で購読された方にお送りしています。',
        'notice_intro' => 'SalmonLauncher から重要なお知らせです：',
            'unsub_link' => '購読解除',
            'footer_contact' => 'このメールに返信するか、次のアドレスへ： ',
        ],
    ];
    return $L[$lang] ?? $L['en'];
}
