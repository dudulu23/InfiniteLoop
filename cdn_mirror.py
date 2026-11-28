"""Local caching mirror for the CDN a PGR client downloads its resources from.

The client takes its resource CDN list from the ``config.tab`` the server/bridge hands
it (``PrimaryCdns``/``SecondaryCdns``) and downloads the build the CDN still hosts.
Kuro deletes old builds, so a reinstall weeks later cannot finish. This process fetches
each requested path from the official CDN once, keeps the bytes on disk under
``<cache>/<path>``, and serves them from disk afterwards (also with ``--offline``).

It is a plain HTTP static mirror: it knows nothing about the protocol, no payload is
captured into the repository, and the cache is the CDN's own tree.

    python cdn_mirror.py --port 8090 \
        --upstream http://prod-zspns-txcdn.kurogame.com \
        --upstream http://prod-zspnsalicdn.kurogame.com

Then point the client at ``http://<this host>:8090/prod`` (the mirror prints the URL).
For the Android bridge that is ``ASCNET_CDN_MIRROR`` (see Docs/android-no-root.md).
"""

import argparse
import mimetypes
import socket
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import unquote, urlsplit
from urllib.request import Request, urlopen

USER_AGENT = "AscNetCdnMirror/1.0"
CHUNK = 1 << 20  # 1 MiB
MISSING_LOG = "_missing.log"

# The client only cares about a few textual types; everything else is opaque bytes.
CONTENT_TYPES = {
    ".json": "application/json",
    ".tab": "text/plain; charset=utf-8",
    ".txt": "text/plain; charset=utf-8",
    ".html": "text/html; charset=utf-8",
    ".ab": "application/octet-stream",
    ".uab": "application/octet-stream",
    ".bytes": "application/octet-stream",
    ".krzip": "application/octet-stream",
}


class UnsatisfiableRange(Exception):
    pass


class UpstreamMissing(Exception):
    def __init__(self, errors):
        self.errors = errors
        super().__init__("; ".join(f"{base}: {reason}" for base, reason in errors) or "no upstream")


def cache_target(root, path):
    """Map a request path onto the cache tree, refusing anything that escapes it."""
    path = unquote(path)
    if "\x00" in path or "\\" in path:
        raise ValueError(f"unsupported path: {path!r}")

    segments = [segment for segment in path.split("/") if segment not in ("", ".")]
    if not segments or any(segment == ".." or ":" in segment for segment in segments):
        raise ValueError(f"unsupported path: {path!r}")

    target = root.joinpath(*segments).resolve()
    root = root.resolve()
    if target != root and root not in target.parents:
        raise ValueError(f"path escapes the cache: {path!r}")
    return target


def parse_range(header, size):
    """Return ``(start, end)`` for a single byte range, ``None`` to send the whole file."""
    if not header:
        return None

    header = header.strip()
    if not header.lower().startswith("bytes=") or "," in header:
        return None

    first, _, last = header[6:].strip().partition("-")
    try:
        if not first:
            suffix = int(last)
            if suffix <= 0:
                return None
            return max(0, size - suffix), size - 1
        start = int(first)
        end = int(last) if last.strip() else size - 1
    except ValueError:
        return None

    if start >= size or end < start:
        raise UnsatisfiableRange()
    return start, min(end, size - 1)


def content_type(path):
    return CONTENT_TYPES.get(path.suffix.lower()) or mimetypes.guess_type(path.name)[0] or "application/octet-stream"


def fetch_to_cache(server, target, split):
    """Download the whole object once, atomically. Serialised per path.

    Returns True when this call stored the object, False when another request had
    already filled it.
    """
    with server.lock_for(target):
        if target.is_file():
            return False

        target.parent.mkdir(parents=True, exist_ok=True)
        part = target.with_name(target.name + ".ascnet-part")
        errors = []

        for base in server.upstreams:
            url = base + split.path + (f"?{split.query}" if split.query else "")
            try:
                response = urlopen(Request(url, headers={"User-Agent": USER_AGENT}), timeout=server.timeout)
            except HTTPError as exc:
                errors.append((base, exc.code))
                exc.close()
                continue
            except (URLError, OSError) as exc:
                errors.append((base, exc))
                continue

            with response:
                if response.status != 200:
                    errors.append((base, response.status))
                    continue

                expected = response.headers.get("Content-Length")
                written = 0
                try:
                    with open(part, "wb") as handle:
                        while True:
                            chunk = response.read(CHUNK)
                            if not chunk:
                                break
                            handle.write(chunk)
                            written += len(chunk)
                    if expected is not None and written != int(expected):
                        raise OSError(f"short read: {written} of {expected} bytes")
                    part.replace(target)
                except OSError as exc:
                    errors.append((base, exc))
                    continue
                finally:
                    if part.exists():
                        part.unlink()

                server.echo(f"MISS {split.path} <- {base} ({written} bytes)")
                return True

        raise UpstreamMissing(errors)


class MirrorServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def __init__(self, address, cache_dir, upstreams, offline=False, timeout=30.0, echo=print):
        super().__init__(address, MirrorHandler)
        self.cache_dir = Path(cache_dir)
        self.cache_dir.mkdir(parents=True, exist_ok=True)
        self.upstreams = [base.rstrip("/") for base in upstreams]
        if not self.upstreams and not offline:
            raise ValueError("at least one upstream is required unless the mirror is offline")
        self.offline = offline
        self.timeout = timeout
        self.echo = echo
        self._locks = {}
        self._locks_guard = threading.Lock()

    def lock_for(self, target):
        with self._locks_guard:
            lock = self._locks.get(target)
            if lock is None:
                lock = self._locks[target] = threading.Lock()
            return lock

    def note_missing(self, path):
        with self._locks_guard:
            with open(self.cache_dir / MISSING_LOG, "a", encoding="utf-8") as handle:
                handle.write(path + "\n")


class MirrorHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "AscNetCdnMirror/1.0"

    def log_message(self, fmt, *args):
        # The mirror prints its own one-line events instead of the default access log.
        pass

    def do_GET(self):
        self._serve(head=False)

    def do_HEAD(self):
        self._serve(head=True)

    def _serve(self, head):
        split = urlsplit(self.path)
        try:
            target = cache_target(self.server.cache_dir, split.path)
        except ValueError as exc:
            self._error(400, str(exc))
            return

        fetched = False
        if not target.is_file():
            if head:
                self._head_upstream(split)
                return
            if self.server.offline:
                self.server.note_missing(split.path)
                self._error(404, f"not cached: {split.path}")
                return

            try:
                fetched = fetch_to_cache(self.server, target, split)
            except UpstreamMissing as exc:
                self._error(404, f"upstream has no {split.path} ({exc})")
                return
            except Exception as exc:  # noqa: BLE001 - any other upstream failure is a gateway error
                self._error(502, f"upstream failure for {split.path}: {exc}")
                return

        self._send_file(target, head, fetched)

    def _head_upstream(self, split):
        errors = []
        for base in self.server.upstreams:
            url = base + split.path + (f"?{split.query}" if split.query else "")
            try:
                response = urlopen(Request(url, headers={"User-Agent": USER_AGENT}, method="HEAD"), timeout=self.server.timeout)
            except HTTPError as exc:
                errors.append((base, exc.code))
                exc.close()
                continue
            except (URLError, OSError) as exc:
                errors.append((base, exc))
                continue

            with response:
                length = response.headers.get("Content-Length", "0")
                self.send_response(200)
                self.send_header("Content-Type", content_type(Path(split.path)))
                self.send_header("Content-Length", length)
                self.send_header("Accept-Ranges", "bytes")
                self.send_header("X-AscNet-Mirror", "upstream")
                self.end_headers()
                return

        self._error(404, f"upstream has no {split.path} ({UpstreamMissing(errors)})")

    def _send_file(self, target, head, fetched=False):
        size = target.stat().st_size
        try:
            byte_range = parse_range(self.headers.get("Range"), size)
        except UnsatisfiableRange:
            self.send_response(416)
            self.send_header("Content-Range", f"bytes */{size}")
            self.send_header("Content-Length", "0")
            self.end_headers()
            return

        if byte_range is None:
            start, end = 0, size - 1
        else:
            start, end = byte_range
        length = max(0, end - start + 1)

        self.send_response(206 if byte_range else 200)
        self.send_header("Content-Type", content_type(target))
        self.send_header("Content-Length", str(length))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("X-AscNet-Mirror", "miss" if fetched else "hit")
        if byte_range:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.end_headers()
        if head or length == 0:
            return

        try:
            with open(target, "rb") as handle:
                handle.seek(start)
                remaining = length
                while remaining > 0:
                    chunk = handle.read(min(CHUNK, remaining))
                    if not chunk:
                        break
                    self.wfile.write(chunk)
                    remaining -= len(chunk)
        except (BrokenPipeError, ConnectionResetError):
            # The client aborted the download (cancel/retry); the cache copy is complete.
            pass

    def _error(self, status, message):
        body = (message + "\n").encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("X-AscNet-Mirror", "error")
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)


def lan_address():
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.connect(("8.8.8.8", 80))
            return sock.getsockname()[0]
    except OSError:
        return "127.0.0.1"


def main(argv=None):
    parser = argparse.ArgumentParser(description="Caching mirror for the client's resource-download CDN.")
    parser.add_argument("--cache", default=str(Path(".runtime") / "cdn-mirror"),
                        help="cache directory; the CDN tree is stored as-is (default: .runtime/cdn-mirror)")
    parser.add_argument("--host", default="0.0.0.0", help="bind address (default: 0.0.0.0)")
    parser.add_argument("--port", type=int, default=8090, help="bind port (default: 8090)")
    parser.add_argument("--upstream", action="append", metavar="BASE",
                        help="official CDN base URL, e.g. http://prod-zspns-txcdn.kurogame.com "
                             "(take PrimaryCdns/SecondaryCdns from config.tab); repeat for failover")
    parser.add_argument("--offline", action="store_true",
                        help="serve only what is cached; never contact an upstream")
    parser.add_argument("--timeout", type=float, default=30.0, help="upstream timeout in seconds (default: 30)")
    parser.add_argument("--quiet", action="store_true", help="do not log stored paths")
    args = parser.parse_args(argv)

    if not args.upstream and not args.offline:
        parser.error("--upstream is required unless --offline is set")

    echo = (lambda message: None) if args.quiet else (lambda message: print(message, flush=True))
    server = MirrorServer((args.host, args.port), args.cache, args.upstream or [], args.offline, args.timeout, echo)

    advertised = args.host if args.host not in ("", "0.0.0.0", "::") else lan_address()
    cache_url = f"http://{advertised}:{server.server_address[1]}/prod"
    print(f"CDN mirror: cache {server.cache_dir} on http://{args.host}:{server.server_address[1]}")
    print(f"  upstreams: {', '.join(server.upstreams) if server.upstreams else '(none, offline)'}")
    print(f"  point the client at: {cache_url}   (ASCNET_CDN_MIRROR={cache_url})")
    if args.offline:
        print(f"  offline: misses are appended to {server.cache_dir / MISSING_LOG}")

    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
