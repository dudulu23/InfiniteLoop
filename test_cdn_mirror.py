import http.server
import sys
import tempfile
import threading
import unittest
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen

import cdn_mirror

FILES = {
    "/prod/client/res/a.bin": b"\x00\x01\x02\x03\x04\x05\x06\x07\x08\x09",
    "/prod/client/res/big.bin": bytes(range(64)) * 8,
    "/prod/client/res/q.bin": b"query-string",
}
QUERY = "/prod/client/res/q.bin?sign=abc&t=1"


class UpstreamHandler(http.server.BaseHTTPRequestHandler):
    """Stand-in for Kuro's CDN: serves FILES, 404s everything else, counts hits."""

    protocol_version = "HTTP/1.1"
    hits = []

    def do_GET(self):
        UpstreamHandler.hits.append(self.path)
        body = FILES.get(self.path.split("?")[0])
        if body is None:
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_HEAD(self):
        UpstreamHandler.hits.append(self.path)
        body = FILES.get(self.path.split("?")[0])
        self.send_response(200 if body is not None else 404)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(len(body)) if body is not None else "0")
        self.end_headers()

    def log_message(self, fmt, *args):
        pass


def start(server):
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


class MirrorTests(unittest.TestCase):
    def setUp(self):
        UpstreamHandler.hits = []
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.cache = Path(self.tmp.name) / "cache"

        self.upstream = start(http.server.ThreadingHTTPServer(("127.0.0.1", 0), UpstreamHandler))
        self.addCleanup(self.upstream.server_close)
        self.addCleanup(self.upstream.shutdown)
        self.upstream_url = f"http://127.0.0.1:{self.upstream.server_address[1]}"

        self.mirror = self.start_mirror([self.upstream_url])
        self.base = f"http://127.0.0.1:{self.mirror.server_address[1]}"

    def start_mirror(self, upstreams, offline=False):
        server = start(cdn_mirror.MirrorServer(("127.0.0.1", 0), self.cache, upstreams, offline, 5.0, lambda _: None))
        self.addCleanup(server.server_close)
        self.addCleanup(server.shutdown)
        return server

    def get(self, path, headers=None, base=None):
        request = Request((base or self.base) + path, headers=headers or {})
        return urlopen(request, timeout=5)

    def expect_error(self, path, headers=None, base=None):
        with self.assertRaises(HTTPError) as caught:
            self.get(path, headers, base)
        error = caught.exception
        try:
            return error.code, dict(error.headers), error.read()
        finally:
            error.close()

    def test_miss_stores_once_then_serves_from_disk(self):
        with self.get("/prod/client/res/a.bin") as response:
            self.assertEqual(200, response.status)
            self.assertEqual("miss", response.headers["X-AscNet-Mirror"])
            self.assertEqual(FILES["/prod/client/res/a.bin"], response.read())

        self.assertTrue((self.cache / "prod/client/res/a.bin").is_file())

        with self.get("/prod/client/res/a.bin") as response:
            self.assertEqual("hit", response.headers["X-AscNet-Mirror"])
            self.assertEqual(FILES["/prod/client/res/a.bin"], response.read())

        self.assertEqual(["/prod/client/res/a.bin"], UpstreamHandler.hits)

    def test_range_is_sliced_and_reported(self):
        self.get("/prod/client/res/big.bin").read()

        with self.get("/prod/client/res/big.bin", {"Range": "bytes=10-19"}) as response:
            self.assertEqual(206, response.status)
            self.assertEqual(10, int(response.headers["Content-Length"]))
            self.assertEqual(
                f"bytes 10-19/{len(FILES['/prod/client/res/big.bin'])}", response.headers["Content-Range"])
            self.assertEqual(FILES["/prod/client/res/big.bin"][10:20], response.read())

    def test_cold_range_fetches_the_whole_object_once(self):
        # The parallel downloader asks for chunks; the first one still has to fill the cache.
        with self.get("/prod/client/res/big.bin", {"Range": "bytes=100-163"}) as response:
            self.assertEqual(206, response.status)
            self.assertEqual(FILES["/prod/client/res/big.bin"][100:164], response.read())

        self.assertEqual(1, len(UpstreamHandler.hits))
        with self.get("/prod/client/res/big.bin", {"Range": "bytes=0-7"}) as response:
            self.assertEqual(206, response.status)
            self.assertEqual(FILES["/prod/client/res/big.bin"][:8], response.read())
        self.assertEqual(1, len(UpstreamHandler.hits))

    def test_parallel_cold_requests_fetch_the_object_once(self):
        # The client's downloader opens 3-7 connections per file; only the first may hit Kuro.
        results = []

        def worker(start):
            with self.get("/prod/client/res/big.bin", {"Range": f"bytes={start}-{start + 15}"}) as response:
                results.append((start, response.read()))

        threads = [threading.Thread(target=worker, args=(start,)) for start in (0, 16, 32, 48, 64, 80)]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join(timeout=10)

        self.assertEqual(1, len(UpstreamHandler.hits))
        self.assertEqual(6, len(results))
        for start, body in results:
            self.assertEqual(FILES["/prod/client/res/big.bin"][start:start + 16], body)

    def test_unsatisfiable_range_is_416(self):
        self.get("/prod/client/res/a.bin").read()
        code, headers, _ = self.expect_error("/prod/client/res/a.bin", {"Range": "bytes=500-600"})
        self.assertEqual(416, code)
        self.assertEqual(f"bytes */{len(FILES['/prod/client/res/a.bin'])}", headers["Content-Range"])

    def test_upstream_404_is_not_cached(self):
        code, _, _ = self.expect_error("/prod/client/res/gone.bin")
        self.assertEqual(404, code)
        self.assertFalse((self.cache / "prod/client/res/gone.bin").exists())

    def test_path_traversal_is_rejected(self):
        for path in ("/prod/../../etc/passwd", "/prod/..%2f..%2fsecret", "/prod/a%5c..%5cb"):
            with self.subTest(path=path):
                code, _, _ = self.expect_error(path)
                self.assertEqual(400, code)

    def test_query_string_is_not_part_of_the_cache_key(self):
        with self.get(QUERY) as response:
            self.assertEqual(200, response.status)
            response.read()
        self.assertTrue((self.cache / "prod/client/res/q.bin").is_file())
        self.assertEqual([QUERY], UpstreamHandler.hits)

    def test_head_reports_upstream_headers_without_caching(self):
        with self.get("/prod/client/res/a.bin") as _:
            pass
        self.mirror.shutdown()

        head_only = self.start_mirror([self.upstream_url])
        base = f"http://127.0.0.1:{head_only.server_address[1]}"
        request = Request(base + "/prod/client/res/big.bin", method="HEAD")
        with urlopen(request, timeout=5) as response:
            self.assertEqual(200, response.status)
            self.assertEqual(str(len(FILES["/prod/client/res/big.bin"])), response.headers["Content-Length"])
        self.assertFalse((self.cache / "prod/client/res/big.bin").exists())

    def test_offline_serves_only_the_cache_and_records_misses(self):
        self.get("/prod/client/res/a.bin").read()

        offline = self.start_mirror([], offline=True)
        base = f"http://127.0.0.1:{offline.server_address[1]}"

        with urlopen(base + "/prod/client/res/a.bin", timeout=5) as response:
            self.assertEqual("hit", response.headers["X-AscNet-Mirror"])
            self.assertEqual(FILES["/prod/client/res/a.bin"], response.read())

        code, _, _ = self.expect_error("/prod/client/res/missing.bin", base=base)
        self.assertEqual(404, code)
        self.assertIn("/prod/client/res/missing.bin", (self.cache / cdn_mirror.MISSING_LOG).read_text(encoding="utf-8"))

    def test_dead_first_upstream_falls_over_to_the_next(self):
        self.mirror.shutdown()
        mirror = self.start_mirror(["http://127.0.0.1:9", self.upstream_url])
        base = f"http://127.0.0.1:{mirror.server_address[1]}"
        with urlopen(base + "/prod/client/res/a.bin", timeout=5) as response:
            self.assertEqual(FILES["/prod/client/res/a.bin"], response.read())


def live_smoke():
    """Opt-in: run against the real CN CDN and then with the upstream gone."""
    config = "/prod/client/config/tAWC541FSRl5WHwq/com.kurogame.haru.kuro/4.9.0/standalone/config.tab"
    with tempfile.TemporaryDirectory() as tmp:
        cache = Path(tmp) / "cache"
        upstreams = ["http://prod-zspns-txcdn.kurogame.com", "http://prod-zspnsalicdn.kurogame.com"]
        online = start(cdn_mirror.MirrorServer(("127.0.0.1", 0), cache, upstreams, False, 20.0, print))

        with urlopen(f"http://127.0.0.1:{online.server_address[1]}{config}", timeout=20) as response:
            body = response.read()
            print(f"online : {response.status} {len(body)} bytes ({response.headers['X-AscNet-Mirror']})")
        assert b"PrimaryCdns" in body, "config.tab did not come back from the mirror"

        offline = start(cdn_mirror.MirrorServer(("127.0.0.1", 0), cache, [], True, 5.0, print))
        with urlopen(f"http://127.0.0.1:{offline.server_address[1]}{config}", timeout=20) as response:
            cached = response.read()
            print(f"offline: {response.status} {len(cached)} bytes ({response.headers['X-AscNet-Mirror']})")
        assert cached == body, "offline copy differs from the fetched one"

        for server in (online, offline):
            server.shutdown()
            server.server_close()
    print("live smoke passed")


if __name__ == "__main__":
    if "--live" in sys.argv:
        live_smoke()
    else:
        unittest.main()
