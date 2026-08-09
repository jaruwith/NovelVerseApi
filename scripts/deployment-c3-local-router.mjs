import http from "node:http";

const port = Number(process.argv[2]);
const apiPort = Number(process.argv[3]);
const frontendPort = Number(process.argv[4]);

const server = http.createServer((request, response) => {
  const path = request.url ?? "/";
  const api = path === "/api" || path.startsWith("/api/");
  const upstream = http.request({
    host: "127.0.0.1",
    port: api ? apiPort : frontendPort,
    method: request.method,
    path,
    headers: { ...request.headers, host: `localhost:${api ? apiPort : frontendPort}` },
  }, upstreamResponse => {
    response.writeHead(upstreamResponse.statusCode ?? 502, upstreamResponse.headers);
    upstreamResponse.pipe(response);
  });
  upstream.on("error", error => {
    response.writeHead(502, { "content-type": "text/plain" });
    response.end(`temporary topology router error: ${error.code ?? "unknown"}`);
  });
  request.pipe(upstream);
});

server.listen(port, "127.0.0.1");
for (const signal of ["SIGINT", "SIGTERM"]) {
  process.on(signal, () => server.close(() => process.exit(0)));
}
