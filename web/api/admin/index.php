<?php
/** Minimal admin panel: token login → subscriber + message lists + CSV export. */
declare(strict_types=1);
session_start();
require __DIR__ . '/../bootstrap.php';

$cfg = load_config();
$adminToken = (string) ($cfg['admin_token'] ?? '');
if ($adminToken === '') { http_response_code(500); exit('backend not configured'); }

$err = '';
if (($_SERVER['REQUEST_METHOD'] ?? 'GET') === 'POST') {
    $tok = (string) ($_POST['token'] ?? '');
    if (hash_equals($adminToken, $tok)) {
        $_SESSION['sl_admin'] = hash('sha256', $tok);
        header('Location: ' . $_SERVER['REQUEST_URI']);
        exit;
    }
    $err = 'wrong token';
}
if (empty($_SESSION['sl_admin']) || !hash_equals(hash('sha256', $adminToken), (string) $_SESSION['sl_admin'])) {
    ?><!doctype html><meta charset="utf-8"><title>SalmonLauncher admin</title>
    <body style="font-family:sans-serif;background:#FAFAF7;display:grid;place-items:center;height:100vh;margin:0">
    <form method="post" style="background:#fff;border:1px solid #E4E6EA;border-radius:10px;padding:28px;width:300px">
      <h2 style="margin:0 0 14px;font-size:18px">SalmonLauncher admin</h2>
      <?php if ($err !== '') echo '<p style="color:#C93F2E;margin:0 0 10px;font-size:13px">' . htmlspecialchars($err) . '</p>'; ?>
      <input name="token" type="password" placeholder="admin token" required style="width:100%;box-sizing:border-box;padding:9px 11px;border:1px solid #D2D5DB;border-radius:8px;margin-bottom:12px">
      <button style="width:100%;padding:10px;background:#C93F2E;color:#fff;border:0;border-radius:8px;font-weight:600;cursor:pointer">Sign in</button>
    </form></body><?php
    exit;
}
if (isset($_GET['logout'])) { session_destroy(); header('Location: ./'); exit; }

$pdo = db();

// actions
if (isset($_GET['csv'])) {
    if ($_GET['csv'] === 'subscribers') {
        header('Content-Type: text/csv; charset=utf-8');
        header('Content-Disposition: attachment; filename=subscribers.csv');
        $out = fopen('php://output', 'w');
        fputcsv($out, ['email', 'lang', 'status', 'created_at', 'confirmed_at']);
        foreach ($pdo->query('SELECT email, lang, status, created_at, confirmed_at FROM subscribers ORDER BY id DESC') as $r) {
            fputcsv($out, $r);
        }
        exit;
    }
}
if (isset($_GET['read'])) {
    $pdo->prepare('UPDATE messages SET read = 1 WHERE id = ?')->execute([(int) $_GET['read']]);
    header('Location: ./#messages'); exit;
}
if (isset($_GET['delmsg'])) {
    $pdo->prepare('DELETE FROM messages WHERE id = ?')->execute([(int) $_GET['delmsg']]);
    header('Location: ./#messages'); exit;
}
if (isset($_GET['delsub'])) {
    $pdo->prepare('DELETE FROM subscribers WHERE id = ?')->execute([(int) $_GET['delsub']]);
    header('Location: ./#subscribers'); exit;
}

$subs = $pdo->query('SELECT * FROM subscribers ORDER BY id DESC LIMIT 500')->fetchAll();
$msgs = $pdo->query('SELECT * FROM messages ORDER BY id DESC LIMIT 500')->fetchAll();
$st = $pdo->query('SELECT status, COUNT(*) c FROM subscribers GROUP BY status');
$stats = [];
foreach ($st as $r) { $stats[$r['status']] = (int) $r['c']; }
$h = fn($s) => htmlspecialchars((string) $s, ENT_QUOTES, 'UTF-8');
?><!doctype html><html lang="en"><meta charset="utf-8"><title>SalmonLauncher admin</title>
<style>
 body{font-family:sans-serif;background:#FAFAF7;color:#171A1F;margin:0}
 .wrap{max-width:1000px;margin:0 auto;padding:24px}
 h1{font-size:20px} h2{font-size:16px;margin:28px 0 10px}
 table{border-collapse:collapse;width:100%;background:#fff;border:1px solid #E4E6EA;font-size:13px}
 th,td{text-align:left;padding:7px 10px;border-bottom:1px solid #EFEFF2;vertical-align:top}
 th{background:#F1F2F4;font-weight:600}
 .pill{display:inline-block;padding:1px 8px;border-radius:99px;font-size:11px;background:#E8F3EC;color:#2E8B57}
 .pill.pending{background:#FBF3E2;color:#B07A1E}.pill.unsub{background:#F1F2F4;color:#8A9099}
 a{color:#C93F2E} .m{max-width:420px;white-space:pre-wrap;font-size:12.5px}
 .top{display:flex;gap:16px;align-items:center;justify-content:space-between}
</style>
<div class="wrap">
 <div class="top"><h1>SalmonLauncher admin</h1>
  <span><a href="?csv=subscribers">Export subscribers CSV</a> · <a href="?logout=1">Logout</a></span></div>
 <p style="color:#59626E;font-size:13px">
   Confirmed: <b><?= $stats['confirmed'] ?? 0 ?></b> · Pending: <b><?= $stats['pending'] ?? 0 ?></b> · Unsubscribed: <b><?= $stats['unsub'] ?? 0 ?></b>
   · Messages: <b><?= count($msgs) ?></b></p>

 <h2 id="subscribers">Subscribers</h2>
 <table><tr><th>#</th><th>Email</th><th>Lang</th><th>Status</th><th>Created</th><th>Last sent</th><th></th></tr>
 <?php foreach ($subs as $r): ?>
  <tr><td><?= (int) $r['id'] ?></td><td><?= $h($r['email']) ?></td><td><?= $h($r['lang']) ?></td>
   <td><span class="pill <?= $h($r['status']) ?>"><?= $h($r['status']) ?></span></td>
   <td><?= $h(substr((string) $r['created_at'], 0, 10)) ?></td>
   <td><?= $h((string) $r['last_sent']) ?></td>
   <td><a href="?delsub=<?= (int) $r['id'] ?>" onclick="return confirm('Delete this subscriber?')">del</a></td></tr>
 <?php endforeach; if (!$subs) echo '<tr><td colspan="7" style="color:#8A9099">empty</td></tr>'; ?>
 </table>

 <h2 id="messages">Messages</h2>
 <table><tr><th>#</th><th>From</th><th>Message</th><th>Date</th><th></th></tr>
 <?php foreach ($msgs as $r): ?>
  <tr style="<?= $r['read'] ? '' : 'background:#FFF8F6' ?>">
   <td><?= (int) $r['id'] ?></td>
   <td><?= $h($r['name'] ?: '—') ?><br><span style="color:#59626E"><?= $h($r['email']) ?></span><br><span style="color:#8A9099;font-size:11px"><?= $h($r['lang']) ?> · <?= $h($r['ip']) ?></span></td>
   <td class="m"><?= $h($r['body']) ?></td>
   <td style="font-size:12px;color:#59626E"><?= $h(substr((string) $r['created_at'], 0, 16)) ?></td>
   <td><a href="?read=<?= (int) $r['id'] ?>">read</a> · <a href="?delmsg=<?= (int) $r['id'] ?>" onclick="return confirm('Delete?')">del</a></td></tr>
 <?php endforeach; if (!$msgs) echo '<tr><td colspan="5" style="color:#8A9099">empty</td></tr>'; ?>
 </table>
</div></html>
