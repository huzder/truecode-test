#!/usr/bin/env python3

import argparse
from collections import defaultdict
from dataclasses import dataclass
import math
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import subprocess
import sys
from xml.etree import ElementTree


HUNK = re.compile(rb"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", re.MULTILINE)
CONDITION = re.compile(r"(\d+(?:\.\d+)?)%\s*\(\s*(\d+)\s*/\s*(\d+)\s*\)")


class GateError(Exception):
    pass


@dataclass(frozen=True)
class LineCoverage:
    hit: bool
    branches_hit: int
    branches_total: int


@dataclass(frozen=True)
class Edit:
    old_start: int
    old_count: int
    new_start: int
    new_count: int


@dataclass(frozen=True)
class FileChange:
    old_path: str
    new_path: str
    old_blob: str
    new_blob: str


def git(*args):
    environment = {**os.environ, "LC_ALL": "C"}
    environment.pop("GIT_DIFF_OPTS", None)
    result = subprocess.run(
        ["git", *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        env=environment,
    )
    if result.returncode:
        error = result.stderr.decode(errors="replace").strip()
        raise GateError(f"git {args[0]} failed: {error}")
    return result.stdout


def commit(ref):
    return git("rev-parse", "--verify", "--end-of-options", f"{ref}^{{commit}}").strip().decode()


def tracked_sources(commit_id):
    sources = set()
    for record in git("ls-tree", "-rz", "--full-tree", commit_id).split(b"\0"):
        if not record:
            continue
        header, filename = record.split(b"\t", 1)
        path = os.fsdecode(filename)
        if header.startswith((b"100644 ", b"100755 ")) and path.lower().endswith(".cs"):
            sources.add(path)
    return sources


def is_production(path):
    directories = (part.casefold() for part in PurePosixPath(path).parts[:-1])
    return not any(part in {"test", "tests"} or part.endswith((".test", ".tests")) for part in directories)


def tracked_changes(base, head):
    raw = git(
        "diff", "--raw", "-z", "--no-abbrev", "--no-ext-diff", "--no-textconv",
        "--no-relative", "--find-renames=50%", base, head, "--",
    )
    records = iter(raw.split(b"\0"))
    for record in records:
        if not record:
            continue
        _, _, old_blob, new_blob, status = record.decode().split()
        old_path = new_path = os.fsdecode(next(records))
        if status.startswith(("R", "C")):
            new_path = os.fsdecode(next(records))
        if status.startswith(("A", "C")):
            old_path = ""
        elif status == "D":
            new_path = ""
        yield FileChange(old_path, new_path, old_blob, new_blob)


def file_edits(change):
    if change.old_blob == change.new_blob:
        return []
    patch = git(
        "diff", "--unified=0", "--no-color", "--no-ext-diff", "--no-textconv",
        "--inter-hunk-context=0", "--no-indent-heuristic", "--diff-algorithm=myers",
        change.old_blob, change.new_blob, "--",
    )
    edits = []
    for match in HUNK.finditer(patch):
        old_start, old_count, new_start, new_count = (int(value or 1) for value in match.groups())
        # For zero lines Git reports the preceding line, not the start of the new range.
        edits.append(Edit(old_start + (old_count == 0), old_count,
                          new_start + (new_count == 0), new_count))
    return edits or None


def normalized_path(path):
    return posixpath.normpath(path.replace("\\", "/"))


def source_path(filename, source_roots, tracked_by_name):
    filename = normalized_path(filename)
    matching_names = tracked_by_name.get(posixpath.basename(filename), ())
    if filename in matching_names:
        return filename

    paths = [filename]
    if not posixpath.isabs(filename) and not re.match(r"^[A-Za-z]:/", filename):
        paths.extend(posixpath.normpath(posixpath.join(root, filename)) for root in source_roots)

    matches = {
        tracked for tracked in matching_names
        if any(path == tracked or path.endswith("/" + tracked) for path in paths)
    }
    if not matches:
        return None
    longest = max(len(path) for path in matches)
    best = sorted(path for path in matches if len(path) == longest)
    if len(best) > 1:
        raise GateError(f"ambiguous coverage source {filename}: {', '.join(best)}")
    return best[0]


def uint(element, name, location):
    value = element.get(name, "")
    if not re.fullmatch(r"[0-9]+", value):
        raise GateError(f"{location}: missing or invalid {name}")
    return int(value)


def validate_summary(root, report, files):
    measured = [line for lines in files.values() for line in lines.values()]
    metrics = (
        ("line", "lines", len(measured), sum(line.hit for line in measured)),
        ("branch", "branches", sum(line.branches_total for line in measured),
         sum(line.branches_hit for line in measured)),
    )
    for label, metric, measured_total, measured_hit in metrics:
        total = uint(root, f"{metric}-valid", report)
        hit = uint(root, f"{metric}-covered", report)
        try:
            rate = float(root.get(f"{label}-rate", ""))
        except ValueError:
            rate = math.nan
        if hit > total or not 0 <= rate <= 1:
            raise GateError(f"{report}: invalid {label} coverage totals or rate")
        if measured_hit > hit or measured_total - measured_hit > total - hit:
            raise GateError(f"{report}: {label} coverage totals contradict measured production lines")


def line_coverage(line, location):
    hit = uint(line, "hits", location) > 0
    branch = line.get("branch", "").lower()
    count = line.get("condition-coverage")
    if branch == "false" and count is None:
        return LineCoverage(hit, 0, 0)
    match = CONDITION.fullmatch(count or "")
    if branch not in {"true", "false"} or not match:
        raise GateError(f"{location}: missing or invalid branch coverage")
    rate = float(match[1])
    covered, total = int(match[2]), int(match[3])
    if branch == "false" and not total and not covered and 0 <= rate <= 100:
        return LineCoverage(hit, 0, 0)
    if branch != "true" or not total or covered > total or not 0 <= rate <= 100:
        raise GateError(f"{location}: invalid branch coverage count {covered}/{total}")
    if abs(rate - 100 * covered / total) >= 1:
        raise GateError(f"{location}: branch percentage contradicts count {covered}/{total}")
    return LineCoverage(hit, covered, total)


def read_coverage(results, sources, label):
    reports = sorted(results.rglob("coverage.cobertura.xml")) if results.is_dir() else []
    if len(reports) != 1:
        raise GateError(f"{label}: expected exactly one coverage.cobertura.xml in {results}, found {len(reports)}")
    report = reports[0]
    try:
        root = ElementTree.parse(report).getroot()
    except ElementTree.ParseError as error:
        raise GateError(f"{report}: invalid XML: {error}") from error
    if root.tag != "coverage" or root.find("packages") is None:
        raise GateError(f"{report}: invalid Cobertura structure")

    source_roots = [normalized_path(source.text.strip()) for source in root.findall("./sources/source")
                    if source.text and source.text.strip()]
    tracked_by_name = defaultdict(set)
    for path in sources:
        tracked_by_name[posixpath.basename(path)].add(path)

    files = defaultdict(dict)
    for cls in root.findall("./packages/package/classes/class"):
        filename = cls.get("filename")
        if not filename:
            raise GateError(f"{report}: class {cls.get('name', '')} has no filename")
        path = source_path(filename, source_roots, tracked_by_name)
        if path is None or not is_production(path):
            continue
        lines = files[path]
        for line in cls.findall("./lines/line"):
            number = uint(line, "number", f"{path} in {report}")
            if not number:
                raise GateError(f"{path} in {report}: line numbers start at 1")
            new = line_coverage(line, f"{path}:{number} in {report}")
            previous = lines.get(number)
            lines[number] = new if previous is None else LineCoverage(
                previous.hit or new.hit,
                previous.branches_hit + new.branches_hit,
                previous.branches_total + new.branches_total,
            )

    validate_summary(root, report, files)
    if not any(files.values()):
        raise GateError(f"{label}: {report} contains no tracked production line measurements")
    return files


def added_lines(lines, edits):
    if edits is None:
        yield from sorted(lines)
        return
    spans = iter((edit.new_start, edit.new_start + edit.new_count) for edit in edits if edit.new_count)
    span = next(spans, None)
    for line in sorted(lines):
        while span and line >= span[1]:
            span = next(spans, None)
        if span and line >= span[0]:
            yield line


def unchanged_lines(lines, edits):
    if edits is None:
        return
    shift = 0
    edit_iter = iter(edits)
    edit = next(edit_iter, None)
    for line in sorted(lines):
        while edit and line >= edit.old_start + edit.old_count:
            shift += edit.new_count - edit.old_count
            edit = next(edit_iter, None)
        if edit is None or line < edit.old_start:
            yield line, line + shift


def check_added(path, lines, edits):
    for number in added_lines(lines, edits):
        line = lines[number]
        if not line.hit:
            yield f"{path}:{number}: changed executable line is not covered"
        if line.branches_hit < line.branches_total:
            yield f"{path}:{number}: changed line covers {line.branches_hit}/{line.branches_total} branches"


def check_unchanged(old_path, path, old_lines, lines, edits):
    for old_number, new_number in unchanged_lines(old_lines, edits):
        previous = old_lines[old_number]
        location = f"{path}:{new_number} (baseline {old_path}:{old_number})"
        current = lines.get(new_number)
        if current is None:
            if previous.hit or previous.branches_hit:
                yield f"{location}: previously covered line is missing from candidate coverage"
            continue
        if previous.hit and not current.hit:
            yield f"{location}: previously covered line is not covered"
        if current.branches_hit < previous.branches_hit:
            yield f"{location}: covered branches decreased from {previous.branches_hit} to {current.branches_hit}"
        if current.branches_total > previous.branches_total and current.branches_hit < current.branches_total:
            yield f"{location}: line with new branches covers {current.branches_hit}/{current.branches_total} branches"


def check_coverage(base, head, base_results, head_results):
    base_sources = tracked_sources(base)
    head_sources = tracked_sources(head)
    baseline = read_coverage(base_results, base_sources, "baseline")
    candidate = read_coverage(head_results, head_sources, "candidate")
    compared_paths = set()

    for change in tracked_changes(base, head):
        old_path, path = change.old_path, change.new_path
        if path not in head_sources or not is_production(path):
            continue
        lines = candidate.get(path, {})
        if old_path in base_sources and is_production(old_path):
            edits = file_edits(change)
            compared_paths.add(old_path)
            yield from check_unchanged(old_path, path, baseline.get(old_path, {}), lines, edits)
        else:
            edits = None
        yield from check_added(path, lines, edits)

    for path in sorted(baseline.keys() & (head_sources - compared_paths)):
        yield from check_unchanged(path, path, baseline[path], candidate.get(path, {}), [])


def main():
    parser = argparse.ArgumentParser(description="Check changed and unchanged .NET production coverage.")
    parser.add_argument("--base-ref", required=True)
    parser.add_argument("--head-ref", required=True)
    parser.add_argument("--base-results", type=Path, required=True)
    parser.add_argument("--head-results", type=Path, required=True)
    args = parser.parse_args()

    try:
        violations = list(check_coverage(commit(args.base_ref), commit(args.head_ref),
                                         args.base_results, args.head_results))
    except (GateError, OSError, ValueError) as error:
        print(f"coverage gate: {error}", file=sys.stderr)
        return 1
    if violations:
        for violation in violations:
            print(violation, file=sys.stderr)
        print(f"Coverage gate failed with {len(violations)} violation(s).", file=sys.stderr)
        return 1
    print("Coverage gate passed.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
