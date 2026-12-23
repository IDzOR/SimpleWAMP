<?php
// SimpleWAMP start page. Replace or delete it freely; without an index file Apache lists the folder itself.
// It runs in every selectable PHP, so keep the syntax of PHP 5.6.

if (isset($_GET['phpinfo'])) {
    phpinfo();
    exit;
}

function h($text)
{
    return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
}

// Read versions from the installed files, so they stay correct after a component is replaced.
function exe_version($path)
{
    $data = is_file($path) ? (string) file_get_contents($path) : '';
    $name = implode('\0', str_split('FileVersion'));
    if (!preg_match('/' . $name . '\0\0\0(?:\0\0)?((?:[\d.]\0)+)/', $data, $match)) {
        return '';
    }
    return preg_replace('/^(\d+\.\d+\.\d+)\.0$/', '$1', str_replace("\0", '', $match[1]));
}

$package = dirname(__DIR__);
// Apache knows which phpMyAdmin belongs to the selected PHP.
$apache = (string) @file_get_contents("$package/components/apache2/conf/httpd.conf");
$pmaFolder = preg_match('~^Alias /phpmyadmin "(.+?)/?"~m', $apache, $match) ? $match[1] : "$package/components/phpmyadmin";
$pma = array();
foreach (glob(addcslashes($pmaFolder, '[]*?') . '/RELEASE-DATE-*') ?: array() as $file) {
    $pma[] = substr(basename($file), 13);
}
usort($pma, 'version_compare');

$settings = @file_get_contents("$package/app/settings/simplewamp.ini") ?: '';
$czech = preg_match('/^language=(\w+)/m', $settings, $match)
    ? $match[1] === 'cs' : isset($_SERVER['HTTP_ACCEPT_LANGUAGE']) && strpos($_SERVER['HTTP_ACCEPT_LANGUAGE'], 'cs') === 0;
$text = $czech
    ? ['index' => 'Obsah složky', 'name' => 'Název', 'changed' => 'Změněno', 'info' => 'Informace o PHP',
        'empty' => 'Zatím tu nic není. Své weby vložte do složky', 'tab' => 'Otevřít na nové kartě']
    : ['index' => 'Index of', 'name' => 'Name', 'changed' => 'Modified', 'info' => 'PHP information',
        'empty' => 'Nothing here yet. Put your sites in', 'tab' => 'Open in a new tab'];

$folders = $files = [];
foreach (scandir(__DIR__) ?: [] as $name) {
    if ($name[0] === '.' || $name === basename(__FILE__)) {
        continue;
    }
    if (is_dir(__DIR__ . "/$name")) {
        $folders[] = $name;
    } else {
        $files[] = $name;
    }
}
natcasesort($folders);
natcasesort($files);
?>
<!doctype html>
<html lang="<?= $czech ? 'cs' : 'en' ?>">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>SimpleWAMP</title>
  <style>
    :root { color-scheme: light dark; --page: #f1f4f8; --card: #fff; --border: #d5dce6; --text: #1b2230; --muted: #5b6577; --link: #4f46e5; --hover: #f4f6fa; }
    @media (prefers-color-scheme: dark) {
      :root { --page: #262a32; --card: #30353f; --border: #444b58; --text: #eceff4; --muted: #a9b2c0; --link: #b8beff; --hover: #3a414d; }
    }
    * { box-sizing: border-box; }
    body { margin: 0; padding: 32px 16px; background: var(--page); color: var(--text); font: 15px/1.5 "Segoe UI", system-ui, sans-serif; }
    main { max-width: 960px; margin: auto; display: grid; gap: 16px; }
    header, section, details { min-width: 0; background: var(--card); border: 1px solid var(--border); border-radius: 8px; overflow: hidden; }
    header { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; padding: 20px; }
    header svg { width: 48px; height: 48px; }
    h1 { margin: 0 auto 0 0; font-size: 24px; }
    header ul { display: flex; flex-wrap: wrap; gap: 4px 20px; margin: 0; padding: 0; list-style: none; color: var(--muted); }
    header strong { color: var(--text); }
    h2, summary { margin: 0; padding: 14px 20px; font-size: 16px; font-weight: 600; }
    summary { cursor: pointer; }
    summary:hover, tbody tr:hover { background: var(--hover); }
    a { color: var(--link); text-decoration: none; }
    a:hover { text-decoration: underline; }
    table { width: 100%; border-collapse: collapse; }
    th, td { padding: 8px 20px; border-top: 1px solid var(--border); text-align: left; overflow-wrap: anywhere; }
    th, td:last-child { color: var(--muted); font-weight: 400; }
    th:last-child, td:last-child { width: 1%; white-space: nowrap; }
    p { margin: 0; padding: 14px 20px; border-top: 1px solid var(--border); color: var(--muted); overflow-wrap: anywhere; }
    iframe { display: block; width: 100%; height: 75vh; border: 0; border-top: 1px solid var(--border); }
  </style>
</head>
<body>
<main>
  <header>
    @@LOGO@@
    <h1>SimpleWAMP</h1>
    <ul>
      <li>Apache <strong><?= h(exe_version("$package/components/apache2/bin/httpd.exe")) ?></strong></li>
      <li>PHP <strong><?= h(PHP_VERSION) ?></strong></li>
      <li>MariaDB <strong><?= h(exe_version("$package/components/mysql/bin/mariadbd.exe")) ?></strong></li>
      <li><a href="/phpmyadmin/">phpMyAdmin <strong><?= h((string) end($pma)) ?></strong></a></li>
    </ul>
  </header>

  <section>
    <h2><?= $text['index'] ?> /</h2>
<?php if ($folders || $files): ?>
    <table>
      <thead><tr><th><?= $text['name'] ?></th><th><?= $text['changed'] ?></th></tr></thead>
      <tbody>
<?php foreach ([[$folders, '/', '📁'], [$files, '', '📄']] as list($names, $slash, $icon)): ?>
<?php foreach ($names as $name): ?>
        <tr><td><?= $icon ?> <a href="<?= rawurlencode($name) . $slash ?>"><?= h($name) . $slash ?></a></td><td><?= date('Y-m-d H:i', (int) @filemtime(__DIR__ . "/$name")) ?></td></tr>
<?php endforeach ?>
<?php endforeach ?>
      </tbody>
    </table>
<?php else: ?>
    <p><?= $text['empty'] ?> <strong><?= h(__DIR__) ?></strong></p>
<?php endif ?>
  </section>

  <details>
    <summary><?= $text['info'] ?></summary>
    <p><a href="?phpinfo" target="_blank"><?= $text['tab'] ?></a></p>
    <iframe src="?phpinfo" title="phpinfo()" loading="lazy"></iframe>
  </details>
</main>
</body>
</html>
