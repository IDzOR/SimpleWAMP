<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <title>SimpleWAMP</title>
</head>
<body>
  <h1>SimpleWAMP</h1>
  <p>Apache is serving this page. Put your project files in the document root.</p>
  <ul>
    <li>Apache @@APACHE@@</li>
    <li>PHP Version <?php echo htmlspecialchars(PHP_VERSION, ENT_QUOTES, 'UTF-8'); ?></li>
    <li>MariaDB @@MARIADB@@</li>
    <li><a href="/phpmyadmin/">phpMyAdmin @@PMA@@</a></li>
  </ul>
</body>
</html>
