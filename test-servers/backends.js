const http = require('http');

const servers = [
  { port: 8081, name: 'Backend-1' },
  { port: 8082, name: 'Backend-2' },
  { port: 8083, name: 'Backend-3' }
];

servers.forEach(config => {
  http.createServer((req, res) => {
    const response = {
      server: config.name,
      timestamp: new Date().toISOString(),
      path: req.url,
      method: req.method
    };
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(response));
  }).listen(config.port, () => {
    console.log(`${config.name} listening on port ${config.port}`);
  });
});
