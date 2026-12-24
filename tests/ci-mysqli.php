<?php
// CI only: copied to disposable packages served on loopback; not shipped in the ZIP.
// Keep the syntax of PHP 5.6, the oldest PHP served by the package.
header('Content-Type: application/json');

$result = [
    'sapi' => PHP_SAPI,
    'version' => PHP_VERSION,
    'loaded_ini' => php_ini_loaded_file(),
    'extension_dir' => ini_get('extension_dir'),
    'error_log' => ini_get('error_log'),
    'display_errors' => ini_get('display_errors'),
    'sql_mode' => null,
    'mysqli_default_port' => ini_get('mysqli.default_port'),
    'mysqli_loaded' => extension_loaded('mysqli'),
    'db_version' => null,
    'error' => null,
];
try {
    if (!$result['mysqli_loaded']) {
        throw new RuntimeException('mysqli is not loaded');
    }
    $port = filter_input(INPUT_GET, 'port', FILTER_VALIDATE_INT,
        ['options' => ['min_range' => 1, 'max_range' => 65535]]);
    if (!$port) {
        throw new RuntimeException('Missing or invalid CI DB port');
    }
    mysqli_report(MYSQLI_REPORT_ERROR | MYSQLI_REPORT_STRICT);
    $connection = mysqli_connect('127.0.0.1', 'root', 'simplew', '', $port);
    $query = mysqli_query($connection, 'SELECT VERSION(), @@GLOBAL.sql_mode');
    list($result['db_version'], $result['sql_mode']) = mysqli_fetch_row($query);
    mysqli_free_result($query);
    mysqli_close($connection);
} catch (Exception $e) {
    $result['error'] = $e->getMessage();
}
// Even a failed mysqli check returns its diagnostics as JSON.
echo json_encode($result, JSON_PARTIAL_OUTPUT_ON_ERROR);
