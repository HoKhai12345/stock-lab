// Chạy microfrontend auth ở máy local: build watch (ghi ra dist) + server tĩnh có CORS cho shell (cổng 4200) nạp.
// (Native Federation 18 khi chạy "ng serve" không phục vụ module expose — Login.js/Routes.js bị 404.)
//   node scripts/dev.js [port=4201]
const { spawn } = require('child_process');
const http = require('http');
const fs = require('fs');
const path = require('path');

const port = Number(process.argv[2] || 4201);
const root = path.join(__dirname, '..', 'dist', 'frontend-auth', 'browser');
const types = { '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.html': 'text/html',
  '.json': 'application/json', '.map': 'application/json', '.ico': 'image/x-icon', '.svg': 'image/svg+xml' };

const ng = spawn('npx', ['ng', 'build', '--configuration', 'development', '--watch'],
  { cwd: path.join(__dirname, '..'), stdio: 'inherit', shell: true });
ng.on('exit', code => process.exit(code ?? 1));

http.createServer((req, res) => {
  const url = decodeURIComponent((req.url || '/').split('?')[0]);
  let file = path.join(root, url);
  if (!file.startsWith(root)) { res.writeHead(403); return res.end(); }
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) file = path.join(root, 'index.html'); // chạy riêng: SPA
  if (!fs.existsSync(file)) { res.writeHead(503); return res.end('Đang build...'); }
  res.writeHead(200, {
    'Content-Type': types[path.extname(file)] || 'application/octet-stream',
    'Cache-Control': 'no-cache',
    'Access-Control-Allow-Origin': '*',
  });
  fs.createReadStream(file).pipe(res);
}).listen(port, () => console.log(`Microfrontend auth: http://localhost:${port}/remoteEntry.json`));
