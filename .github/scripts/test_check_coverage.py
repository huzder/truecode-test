import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


GATE = Path(__file__).with_name("check_coverage.py").resolve()
CALCULATOR_PATH = "Common/Calculator.cs"
CALCULATOR = """namespace Common;
public static class Calculator
{
    public static int Value() => 1;
    public static int Select(bool flag) => flag ? 2 : 3;
    public static int Other(bool flag) => flag ? 3 : 4;
}
"""
ADDED_PATH = "Common/Extra.cs"
ADDED_SOURCE = """namespace Common;
public static class Extra
{
    public static int Value() => 5;
}
"""


class CheckCoverageTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.repo = self.root / "repo"
        self.repo.mkdir()
        self.git("init", "--quiet", "--initial-branch=test")
        self.git("config", "user.name", "Coverage Test")
        self.git("config", "user.email", "coverage-test@example.invalid")
        self.git("config", "core.hooksPath", "/dev/null")

    def git(self, *args):
        return subprocess.check_output(["git", "-c", "core.fsmonitor=false", *args], cwd=self.repo, text=True).strip()

    def commit(self, changes):
        for name, content in changes.items():
            path = self.repo / name
            if content is None:
                path.unlink()
            else:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
        self.git("add", "--all")
        self.git("-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "coverage test")
        return self.git("rev-parse", "HEAD")

    def coverage(self, build, files):
        coverage = ET.Element("coverage")
        ET.SubElement(ET.SubElement(coverage, "sources"), "source").text = str(self.repo)
        package = ET.SubElement(ET.SubElement(coverage, "packages"), "package", name="Common")
        classes = ET.SubElement(package, "classes")
        lines_covered = lines_valid = branches_covered = branches_valid = 0
        for name, records in files.items():
            klass = ET.SubElement(classes, "class", name=Path(name).stem, filename=name)
            lines = ET.SubElement(klass, "lines")
            for number, record in records.items():
                attributes = {"number": str(number), "branch": "false"}
                if isinstance(record, tuple):
                    hits, covered_branches, total_branches = record
                    percent = 100 * covered_branches // total_branches
                    branches_covered += covered_branches
                    branches_valid += total_branches
                    attributes.update({
                        "branch": "true",
                        "condition-coverage": f"{percent}% ({covered_branches}/{total_branches})",
                    })
                else:
                    hits = record
                ET.SubElement(lines, "line", **attributes, hits=str(hits))
                lines_covered += hits > 0
                lines_valid += 1
        coverage.attrib.update({
            "lines-covered": str(lines_covered),
            "lines-valid": str(lines_valid),
            "line-rate": str(lines_covered / lines_valid if lines_valid else 1),
            "branches-covered": str(branches_covered),
            "branches-valid": str(branches_valid),
            "branch-rate": str(branches_covered / branches_valid if branches_valid else 1),
        })

        run = self.root / build
        if build == "head":
            run /= "run"
        run.mkdir(parents=True, exist_ok=True)
        ET.ElementTree(coverage).write(run / "coverage.cobertura.xml", encoding="utf-8")

    def check(self, base, head):
        return subprocess.run(
            [
                sys.executable, str(GATE),
                "--base-ref", base, "--head-ref", head,
                "--base-results", str(self.root / "base"),
                "--head-results", str(self.root / "head"),
            ],
            cwd=self.repo,
            text=True,
            capture_output=True,
            timeout=10,
        )

    def assert_gate(self, result, *, passes, mentions=None):
        output = result.stdout + result.stderr
        self.assertEqual(0 if passes else 1, result.returncode, output)
        if mentions is not None:
            self.assertIn(mentions, output)

    def test_preserves_baseline_for_renamed_file_with_shifted_lines(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR})
        renamed = "Common/Math tools/Calculator.cs"
        head = self.commit({CALCULATOR_PATH: None, renamed: "// Moved code.\n" + CALCULATOR})

        self.coverage("base", {r"C:\checkout\Common\Calculator.cs": {4: 1, 5: (1, 1, 2), 6: (0, 0, 2)}})
        self.coverage("head", {renamed: {5: 1, 6: (1, 1, 2), 7: (0, 0, 2)}})
        self.assert_gate(self.check(base, head), passes=True)

        self.coverage("head", {renamed: {5: 0, 6: (1, 1, 2), 7: (1, 2, 2)}})
        self.assert_gate(self.check(base, head), passes=False, mentions=renamed)

    def test_checks_unchanged_lines_and_branches_for_regressions(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR})
        head = self.commit({"WebApi.Tests/CalculatorTests.cs": "// Tests changed.\n"})
        self.coverage("base", {CALCULATOR_PATH: {4: 1, 5: (1, 2, 2), 6: (0, 0, 2)}})

        for name, coverage in (
            ("line", {4: 0, 5: (1, 2, 2), 6: (1, 2, 2)}),
            ("branch", {4: 1, 5: (1, 1, 2), 6: (1, 2, 2)}),
        ):
            with self.subTest(regression=name):
                self.coverage("head", {CALCULATOR_PATH: coverage})
                self.assert_gate(self.check(base, head), passes=False, mentions=CALCULATOR_PATH)

    def test_requires_full_coverage_of_changed_and_new_executable_lines(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR})
        changed = CALCULATOR.replace("flag ? 2 : 3", "flag ? 2 : 9")
        head = self.commit({CALCULATOR_PATH: changed, ADDED_PATH: ADDED_SOURCE})
        self.coverage("base", {CALCULATOR_PATH: {4: 1, 5: (1, 1, 2), 6: (0, 0, 2)}})

        for branches, added_hits, uncovered in ((1, 1, CALCULATOR_PATH), (2, 0, ADDED_PATH)):
            with self.subTest(uncovered=uncovered):
                self.coverage("head", {
                    CALCULATOR_PATH: {4: 1, 5: (1, branches, 2), 6: (0, 0, 2)},
                    ADDED_PATH: {4: added_hits},
                })
                self.assert_gate(self.check(base, head), passes=False, mentions=uncovered)

        self.coverage("head", {
            CALCULATOR_PATH: {4: 1, 5: (1, 2, 2), 6: (0, 0, 2)},
            ADDED_PATH: {4: 1},
        })
        self.assert_gate(self.check(base, head), passes=True)

    def test_requires_full_coverage_when_multiline_change_adds_branches_to_retained_line(self):
        separated = CALCULATOR.replace("flag ? 2 : 3;", "flag\n        ? 2 : 3;")
        base = self.commit({CALCULATOR_PATH: separated})
        head = self.commit({CALCULATOR_PATH: separated.replace("? 2 : 3;", "&& Other(flag) > 0 ? 2 : 3;")})
        self.coverage("base", {CALCULATOR_PATH: {4: 1, 5: (1, 2, 2)}})

        self.coverage("head", {CALCULATOR_PATH: {4: 1, 5: (1, 2, 4)}})
        self.assert_gate(self.check(base, head), passes=False, mentions=f"{CALCULATOR_PATH}:5")

        self.coverage("head", {CALCULATOR_PATH: {4: 1, 5: (1, 4, 4)}})
        self.assert_gate(self.check(base, head), passes=True)

    def test_ignores_deleted_executable_lines_and_added_comments(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR, ADDED_PATH: ADDED_SOURCE})
        changed = CALCULATOR.replace("    public static int Value() => 1;", "    // No executable line here.")
        head = self.commit({CALCULATOR_PATH: changed, ADDED_PATH: None})

        self.coverage("base", {CALCULATOR_PATH: {4: 1, 5: (1, 1, 2)}, ADDED_PATH: {4: 1}})
        self.coverage("head", {CALCULATOR_PATH: {5: (1, 1, 2)}})
        self.assert_gate(self.check(base, head), passes=True)

    def test_missing_candidate_report_fails_even_without_production_changes(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR})
        head = self.commit({"WebApi.Tests/CalculatorTests.cs": "// Tests changed.\n"})
        self.coverage("base", {CALCULATOR_PATH: {4: 1}})
        self.assert_gate(self.check(base, head), passes=False)

    def test_requires_baseline_report_even_when_existing_code_has_no_coverage(self):
        base = self.commit({CALCULATOR_PATH: CALCULATOR})
        head = self.commit({ADDED_PATH: ADDED_SOURCE})
        self.coverage("head", {CALCULATOR_PATH: {4: 0}, ADDED_PATH: {4: 1}})
        self.assert_gate(self.check(base, head), passes=False)

        self.coverage("base", {CALCULATOR_PATH: {4: 0}})
        self.assert_gate(self.check(base, head), passes=True)


if __name__ == "__main__":
    unittest.main()
