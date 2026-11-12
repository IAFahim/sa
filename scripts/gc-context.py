#!/usr/bin/env python3
"""Export source with gc and save complete UTF-8 Markdown parts."""

import argparse
import codecs
import hashlib
import json
import re
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path


DEFAULT_EXCLUDES = [
    "Tests", "tests", "Tests~", "test", "Samples~", "Samples", "samples",
    "Benchmarks", "benchmarks", "bin", "obj", "Library", "Temp", "Logs",
    "UserSettings", ".git", "worktrees", ".local",
]


def run_gc(executable, root, paths, extensions, excludes, output):
    command = [executable]
    if paths:
        command += ["--paths", *paths]
    command += ["--extension", extensions]
    command += ["--exclude", *excludes, "--no-append", "--output", str(output)]
    result = subprocess.run(command, cwd=root, capture_output=True, encoding="utf-8", errors="replace")
    if result.returncode:
        raise RuntimeError((result.stderr or result.stdout).strip() or "gc failed")
    if not output.is_file() and "No files match" not in result.stdout:
        raise RuntimeError("gc produced no output: " + result.stdout.strip())


def selected_roots(root, recurse, warnings, seen=None):
    seen = set() if seen is None else seen
    root = root.resolve()
    if root in seen:
        return
    seen.add(root)
    yield root
    modules = root / ".gitmodules"
    if not recurse or not modules.is_file():
        return
    result = subprocess.run(
        ["git", "config", "--file", str(modules), "--null", "--get-regexp", r"^submodule\..*\.path$"],
        capture_output=True, encoding="utf-8",
    )
    if result.returncode not in (0, 1):
        raise RuntimeError(result.stderr.strip() or "Cannot read registered submodules")
    for record in result.stdout.split("\0"):
        if not record:
            continue
        _, path = record.split("\n", 1)
        child = (root / path).resolve()
        if not child.is_relative_to(root):
            raise RuntimeError("Submodule path escapes its repository: " + path)
        if not (child / ".git").exists():
            warnings.append("Uninitialized submodule skipped: " + str(child))
            continue
        yield from selected_roots(child, True, warnings, seen)


def render_part(payload, number):
    longest = max((len(m.group()) for m in re.finditer(rb"`+", payload)), default=0)
    fence = b"`" * max(4, longest + 1)
    prefix = f"# Context part {number:03d}\n\n".encode() + fence + b"markdown\n"
    suffix = (b"" if payload.endswith(b"\n") else b"\n") + fence + b"\n"
    return prefix + payload + suffix, len(prefix)


def safe_prefix(data, limit):
    candidate = data[:limit]
    newline = candidate.rfind(b"\n")
    if newline >= 0:
        return candidate[:newline + 1]
    decoder = codecs.getincrementaldecoder("utf-8")(errors="strict")
    return decoder.decode(candidate, final=False).encode("utf-8")


def split_export(source, destination, budget, created):
    parts = []
    source_hash = hashlib.sha256()
    source_bytes = 0
    with source.open("rb") as stream:
        pending = b""
        eof = False
        while True:
            if len(pending) < budget and not eof:
                block = stream.read(budget - len(pending))
                if block:
                    pending += block
                else:
                    eof = True
            if not pending:
                break
            number = len(parts) + 1
            length = min(len(pending), budget)
            while True:
                payload = safe_prefix(pending, length)
                if not payload:
                    raise RuntimeError("Byte limit is too small to contain the next UTF-8 character")
                rendered, offset = render_part(payload, number)
                if len(rendered) <= budget:
                    break
                length = min(len(payload) - 1, len(payload) * budget // len(rendered))
                if length <= 0:
                    raise RuntimeError("Byte limit is too small for Markdown framing")
            filename = f"context-{number:03d}.md"
            target = destination / filename
            with target.open("xb") as output:
                created.append(target)
                output.write(rendered)
            parts.append({
                "file": filename,
                "bytes": len(rendered),
                "sha256": hashlib.sha256(rendered).hexdigest(),
                "payload_offset": offset,
                "payload_bytes": len(payload),
                "source_offset": source_bytes,
            })
            source_hash.update(payload)
            source_bytes += len(payload)
            pending = pending[len(payload):]
    return parts, source_bytes, source_hash.hexdigest()


def parse_args(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", nargs="?", default=".", help="Folder or single file to collect")
    parser.add_argument("-p", "--paths", nargs="+", help="Include filters relative to the target folder")
    parser.add_argument("--unity", action="store_true", help="Select src, Runtime and Editor folders")
    parser.add_argument("--submodules", action="store_true", help="Include initialized registered submodules")
    parser.add_argument("-e", "--extension", default="cs", help="Comma-separated extensions (default: cs)")
    parser.add_argument("--exclude", nargs="+", default=[], help="Additional gc excludes")
    parser.add_argument("--max-bytes", type=int, default=50000, help="Maximum bytes per Markdown part (default: 50000)")
    parser.add_argument("-o", "--output-dir", type=Path, help="New or empty output directory (default: OS temp)")
    parser.add_argument("--gc", dest="gc_executable", help="Path to the Git Copy executable")
    args = parser.parse_args(argv)
    if args.max_bytes < 256:
        parser.error("--max-bytes must be at least 256")
    target = Path(args.target).expanduser().resolve()
    if not target.exists():
        parser.error("Target does not exist: " + str(target))
    if target.is_file() and (args.paths or args.unity or args.submodules):
        parser.error("A single-file target cannot be combined with --paths, --unity or --submodules")
    args.target = target
    args.gc_executable = args.gc_executable or shutil.which("gc")
    if not args.gc_executable:
        parser.error("Git Copy (gc) was not found on PATH; use --gc /path/to/gc")
    args.gc_executable = str(Path(args.gc_executable).expanduser().resolve())
    return args


def main(argv=None):
    started = time.perf_counter()
    args = parse_args(argv)
    target = args.target
    root = target.parent if target.is_file() else target
    paths = [target.name] if target.is_file() else args.paths
    if args.unity and not paths:
        paths = ["src", "Runtime", "Editor"]
    warnings = []
    collected = []
    with tempfile.TemporaryDirectory(prefix="gc-context-render-") as scratch_name:
        scratch = Path(scratch_name)
        combined = scratch / "combined.md"
        with combined.open("wb") as output:
            for index, folder in enumerate(selected_roots(root, args.submodules, warnings)):
                native_output = scratch / f"export-{index}.md"
                run_gc(args.gc_executable, folder, paths, args.extension,
                       [*DEFAULT_EXCLUDES, *args.exclude], native_output)
                if not native_output.is_file() or not native_output.stat().st_size:
                    continue
                label = folder.relative_to(root).as_posix()
                output.write(("# Collected folder: " + (root.name if label == "." else label) + "\n\n").encode())
                with native_output.open("rb") as contents:
                    shutil.copyfileobj(contents, output)
                output.write(b"\n")
                collected.append(str(folder))
        if not collected:
            raise RuntimeError("No files matched. For a superproject, add --submodules; otherwise check the folder and filters.")
        if args.output_dir:
            destination = args.output_dir.expanduser().resolve()
            destination.mkdir(parents=True, exist_ok=True)
            if any(destination.iterdir()):
                raise RuntimeError("Output directory must be empty: " + str(destination))
        else:
            destination = Path(tempfile.mkdtemp(prefix="gc-context-"))
        created = []
        try:
            parts, source_bytes, source_sha256 = split_export(combined, destination, args.max_bytes, created)
            restored = hashlib.sha256()
            for part in parts:
                data = (destination / part["file"]).read_bytes()
                if len(data) > args.max_bytes:
                    raise RuntimeError("A Markdown part exceeds its byte limit")
                data.decode("utf-8")
                restored.update(data[part["payload_offset"]:part["payload_offset"] + part["payload_bytes"]])
            with combined.open("rb") as original:
                expected = hashlib.file_digest(original, "sha256").hexdigest()
            if restored.hexdigest() != expected or source_sha256 != expected:
                raise RuntimeError("Chunk reconstruction verification failed")
            manifest = {
                "target": str(target), "collected_roots": collected,
                "max_bytes": args.max_bytes, "source_bytes": source_bytes,
                "source_sha256": source_sha256, "parts": parts, "warnings": warnings,
            }
            manifest_path = destination / "manifest.json"
            with manifest_path.open("x", encoding="utf-8") as output:
                created.append(manifest_path)
                json.dump(manifest, output, indent=2, ensure_ascii=False)
                output.write("\n")
        except BaseException:
            for path in created:
                path.unlink(missing_ok=True)
            raise
    for part in parts:
        print(destination / part["file"])
    print(f"Folder: {destination}\n{len(parts)} parts; each <= {args.max_bytes:,} bytes; "
          f"{source_bytes:,} export bytes preserved; {(time.perf_counter() - started) * 1000:.1f} ms", file=sys.stderr)
    for warning in warnings:
        print("Warning: " + warning, file=sys.stderr)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (RuntimeError, OSError, UnicodeError) as error:
        print("gc-context: " + str(error), file=sys.stderr)
        sys.exit(1)
