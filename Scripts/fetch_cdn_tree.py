"""Fetch a complete client resource tree straight from the CDN, without the game client.

The client's own update pipeline is only a convenience: every input it uses is a plain,
unauthenticated GET. This tool reads the same manifests, decodes the build index and
downloads every file it lists, so the result is a full offline copy of one build:

    <out>/prod/client/patch/<key>/<pkg>/<version>/<platform>/Release/<svn>/<tree>/<file>

That layout is exactly what `cdn_mirror.py --offline --cache <out>` serves, so a client
installed from nothing can be pointed at this machine and finish its resource download
after Kuro removes the build.

Index format, per-file naming and the sha1 range (whole file, including the 4.9
`HARUINKUROGAME` prefix) are documented in AscNet.Launcher/docs/bundle-resolution.md;
the decoder is the repository's own `pgr_bundles.read_file_table`.

    python Scripts/fetch_cdn_tree.py --base-url http://prod-zspns-txcdn.kurogame.com \
        --out .runtime/cdn-mirror --workers 8

    python Scripts/fetch_cdn_tree.py ... --dry-run          # counts and bytes only
    python Scripts/fetch_cdn_tree.py ... --delta-only       # entries newer than the base
    python Scripts/fetch_cdn_tree.py ... --groups 7000,7001 # official download groups only
"""

import argparse
import hashlib
import http.client
import json
import threading
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

import pgr_bundles

USER_AGENT = "AscNetFetchCdnTree/1.0"
CHUNK = 1 << 20

# One reused HTTP connection per worker thread. Most of the tree is thousands of small
# files, so a fresh TCP handshake per file costs more than the transfer.
_LOCAL = threading.local()


def _connection(url, timeout):
    parts = urlsplit(url)
    key = (parts.scheme, parts.hostname, parts.port)
    connection = getattr(_LOCAL, "connection", None)
    if connection is None or getattr(_LOCAL, "key", None) != key:
        if connection is not None:
            connection.close()
        if parts.scheme == "https":
            connection = http.client.HTTPSConnection(parts.hostname, parts.port or 443, timeout=timeout)
        else:
            connection = http.client.HTTPConnection(parts.hostname, parts.port or 80, timeout=timeout)
        _LOCAL.connection, _LOCAL.key = connection, key
    target = parts.path + (f"?{parts.query}" if parts.query else "")
    return connection, target


def _drop_connection():
    connection = getattr(_LOCAL, "connection", None)
    if connection is not None:
        connection.close()
        _LOCAL.connection = None


def patch_prefix(key, package, version, platform):
    return f"prod/client/patch/{key}/{package}/{version}/{platform}"


def config_prefix(key, package, version, platform):
    return f"prod/client/config/{key}/{package}/{version}/{platform}"


def get_bytes(url, timeout=60, attempts=3):
    last = None
    for attempt in range(1, attempts + 1):
        try:
            with urlopen(Request(url, headers={"User-Agent": USER_AGENT}), timeout=timeout) as response:
                return response.read()
        except HTTPError as exc:
            exc.close()
            last = exc
            if exc.code in (400, 401, 403, 404, 410):
                break
        except (URLError, OSError) as exc:
            last = exc
        time.sleep(min(2 * attempt, 8))
    raise RuntimeError(f"GET {url} failed: {last}")


def fetch_file(url, dest, sha1, size, timeout, attempts):
    """Download one file, verify sha1 and size, then move it into place. Returns bytes written."""
    dest.parent.mkdir(parents=True, exist_ok=True)
    part = dest.with_name(dest.name + ".fetchpart")
    last = None

    for attempt in range(1, attempts + 1):
        digest = hashlib.sha1()
        written = 0
        status = 0
        try:
            connection, target = _connection(url, timeout)
            connection.request("GET", target, headers={"User-Agent": USER_AGENT})
            response = connection.getresponse()
            status = response.status
            if status != 200:
                response.read()
                _drop_connection()
                last = f"HTTP {status}"
                part.unlink(missing_ok=True)
                if status in (400, 401, 403, 404, 410):
                    break
                time.sleep(min(2 * attempt, 10))
                continue
            with open(part, "wb") as handle:
                while True:
                    chunk = response.read(CHUNK)
                    if not chunk:
                        break
                    digest.update(chunk)
                    handle.write(chunk)
                    written += len(chunk)
        except (http.client.HTTPException, OSError) as exc:
            last = str(exc)
            _drop_connection()
            part.unlink(missing_ok=True)
            time.sleep(min(2 * attempt, 10))
            continue

        if written != size:
            last = f"size {written} != {size}"
        elif digest.hexdigest() != sha1:
            last = f"sha1 {digest.hexdigest()} != {sha1}"
        else:
            part.replace(dest)
            return written

        part.unlink(missing_ok=True)
        time.sleep(min(2 * attempt, 10))

    raise RuntimeError(f"{url}: {last}")


def plan_entries(base_url, out, prefix, tree, files, delta_only=False, groups=None, base_svn=None):
    """(url, destination, sha1, size) for every file of one tree."""
    wanted = None
    if groups:
        wanted = set()
        for group in groups:
            wanted.update(files[group] if isinstance(group, str) else group)
    self_prefix = f"{base_url}/{prefix}/Release"
    out_prefix = out / prefix / "Release"

    entries = []
    for name, entry in files.items():
        logical, sha1, size, svn, bases, _flag = entry
        if wanted is not None and name not in wanted:
            continue
        if delta_only and base_svn is not None and str(svn) == str(base_svn):
            continue
        entries.append((f"{self_prefix}/{svn}/{tree}/{name}", out_prefix / str(svn) / tree / name, sha1, size))
    return entries


def load_tree(base_url, out, prefix, tree, build, timeout):
    """Fetch (or reuse) the tree index and return its decoded file table."""
    url = f"{base_url}/{prefix}/Release/{build}/{tree}/index"
    dest = out / prefix / "Release" / str(build) / tree / "index"
    dest.parent.mkdir(parents=True, exist_ok=True)
    if not dest.is_file():
        data = get_bytes(url, timeout)
        dest.write_bytes(data)
        print(f"index {tree}: {len(data)} bytes -> {dest}")
    else:
        print(f"index {tree}: reusing {dest}")

    table = pgr_bundles.read_file_table(dest)
    if table is None:
        raise SystemExit(f"{dest} is not a 4.9 index bundle")
    return table


def main(argv=None):
    parser = argparse.ArgumentParser(description="Download a complete PGR resource tree from the CDN.")
    parser.add_argument("--base-url", required=True, help="CDN base, e.g. http://prod-zspns-txcdn.kurogame.com")
    parser.add_argument("--out", default=str(Path(".runtime") / "cdn-mirror"),
                        help="output root (cdn_mirror.py cache layout; default: .runtime/cdn-mirror)")
    parser.add_argument("--key", default="tAWC541FSRl5WHwq", help="CDN key from the client's config.tab path")
    parser.add_argument("--package", default="com.kurogame.haru.kuro", help="package segment of the patch path")
    parser.add_argument("--version", default="4.9.0", help="version segment of the patch path")
    parser.add_argument("--platform", default="android", choices=["android", "standalone"], help="platform segment")
    parser.add_argument("--build", default=None, help="target build (default: LastBuildVersion.LeastVersionFile)")
    parser.add_argument("--trees", default="matrix,launch", help="comma separated trees (default: matrix,launch)")
    parser.add_argument("--workers", type=int, default=8, help="parallel downloads (default: 8)")
    parser.add_argument("--retries", type=int, default=3, help="attempts per file (default: 3)")
    parser.add_argument("--timeout", type=float, default=60.0, help="per-request timeout seconds (default: 60)")
    parser.add_argument("--delta-only", action="store_true", help="skip files of the base build the package ships")
    parser.add_argument("--groups", default=None, help="comma separated download group ids (index groups)")
    parser.add_argument("--limit", type=int, default=0, help="stop after N files (smoke test)")
    parser.add_argument("--dry-run", action="store_true", help="print the plan, download nothing")
    parser.add_argument("--audit", action="store_true",
                        help="check every planned file against the index (size + sha1), download nothing")
    parser.add_argument("--verify", action="store_true", help="re-hash files that already exist on disk")
    parser.add_argument("--with-config", action="store_true",
                        help="also cache config.tab (needed to serve a client offline later)")
    args = parser.parse_args(argv)

    base_url = args.base_url.rstrip("/")
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    for stale in out.rglob("*.fetchpart"):
        stale.unlink(missing_ok=True)
    prefix = patch_prefix(args.key, args.package, args.version, args.platform)
    trees = [tree.strip() for tree in args.trees.split(",") if tree.strip()]

    # Manifests first: these are the version chain and are rewritten by every release.
    for name in ("Client2Cdn.json", "LastBuildVersion.json"):
        url = f"{base_url}/{prefix}/Release/{name}"
        dest = out / prefix / "Release" / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(get_bytes(url, args.timeout))
        print(f"manifest {name}: {dest.stat().st_size} bytes")

    build = args.build
    if build is None:
        latest = json.loads((out / prefix / "Release" / "LastBuildVersion.json").read_text(encoding="utf-8"))
        build = str(latest["LeastVersionFile"])
    print(f"target build: {build}")

    if args.with_config:
        url = f"{base_url}/{config_prefix(args.key, args.package, args.version, args.platform)}/config.tab"
        dest = out / config_prefix(args.key, args.package, args.version, args.platform) / "config.tab"
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(get_bytes(url, args.timeout))
        print(f"config.tab: {dest.stat().st_size} bytes")

    groups = None
    if args.groups:
        groups = [group.strip() for group in args.groups.split(",") if group.strip()]

    planned = []
    for tree in trees:
        table = load_tree(base_url, out, prefix, tree, build, args.timeout)
        files = table["files"]
        base_svn = min((str(entry[3]) for entry in files.values()), key=lambda value: int(value) if value.isdigit() else 0)
        selected_groups = None
        if groups is not None:
            selected_groups = [files_of_group for group_id, files_of_group in table["groups"].items() if str(group_id) in groups]
            if not selected_groups:
                raise SystemExit(f"none of the groups {groups} exist in the {tree} index")
        entries = plan_entries(base_url, out, prefix, tree, files, args.delta_only, selected_groups, base_svn)
        size = sum(entry[3] for entry in entries)
        print(f"{tree}: {len(entries)} files, {size / 2**20:,.1f} MiB")
        planned.extend(entries)

    if args.limit:
        planned = planned[:args.limit]
    if not planned:
        raise SystemExit("nothing to download")

    total_bytes = sum(entry[3] for entry in planned)
    print(f"total: {len(planned)} files, {total_bytes / 2**20:,.1f} MiB")
    if args.dry_run:
        return 0

    if args.audit:
        problems = []
        for number, (url, dest, sha1, size) in enumerate(planned, 1):
            if not dest.is_file():
                problems.append(f"missing {dest}")
            elif dest.stat().st_size != size:
                problems.append(f"size {dest}: {dest.stat().st_size} != {size}")
            else:
                digest = hashlib.sha1()
                with open(dest, "rb") as handle:
                    for chunk in iter(lambda: handle.read(CHUNK), b""):
                        digest.update(chunk)
                if digest.hexdigest() != sha1:
                    problems.append(f"sha1 {dest}: {digest.hexdigest()} != {sha1}")
            if number % 20000 == 0:
                print(f"audited {number}/{len(planned)}", flush=True)
        print(f"audit: {len(planned)} files, {total_bytes / 2**20:,.1f} MiB, {len(problems)} problems")
        for line in problems[:10]:
            print(" ", line)
        return 1 if problems else 0

    todo = []
    skipped = 0
    for url, dest, sha1, size in planned:
        if dest.is_file() and dest.stat().st_size == size:
            if not args.verify:
                skipped += 1
                continue
            digest = hashlib.sha1()
            with open(dest, "rb") as handle:
                for chunk in iter(lambda: handle.read(CHUNK), b""):
                    digest.update(chunk)
            if digest.hexdigest() == sha1:
                skipped += 1
                continue
        todo.append((url, dest, sha1, size))
    print(f"already present: {skipped}; to download: {len(todo)}")

    if not todo:
        return 0

    start = time.monotonic()
    done = 0
    done_bytes = 0
    failures = []
    lock = threading.Lock()

    def run(job):
        url, dest, sha1, size = job
        return url, fetch_file(url, dest, sha1, size, args.timeout, args.retries)

    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        futures = [pool.submit(run, job) for job in todo]
        for future in as_completed(futures):
            try:
                url, written = future.result()
            except Exception as exc:  # noqa: BLE001 - record and report at the end
                failures.append(str(exc))
                continue
            with lock:
                done += 1
                done_bytes += written
                if done % 200 == 0 or done == len(todo):
                    elapsed = max(time.monotonic() - start, 1e-6)
                    rate = done_bytes / elapsed / 2**20
                    left = (len(todo) - done) / max(done / elapsed, 1e-6) if done else 0
                    print(f"{done}/{len(todo)} files, {done_bytes / 2**30:,.2f} GiB, "
                          f"{rate:,.1f} MiB/s, eta {left / 60:,.1f} min", flush=True)

    summary = {
        "build": build,
        "trees": trees,
        "planned": len(planned),
        "skipped": skipped,
        "downloaded": done,
        "bytes": done_bytes,
        "failed": failures,
        "seconds": round(time.monotonic() - start, 1),
    }
    (out / f"_fetch-{build}.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    if failures:
        (out / "_fetch-failed.log").write_text("\n".join(failures) + "\n", encoding="utf-8")
        print(f"{len(failures)} failures, see {out / '_fetch-failed.log'}")
        return 1
    print("done: tree is complete and verified")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
