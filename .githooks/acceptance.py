from __future__ import annotations

import argparse
from datetime import datetime
import fcntl
from functools import wraps
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
from time import perf_counter


SPECIFICATIONS = Path("specifications")
SKILLS = Path(".agents/skills")
DOMAIN = SKILLS / "generate-domain-specification/references/domain.md"
ADAPTED = SKILLS / "adapt-acceptance-specifications/references/specifications"
CATALOG = ADAPTED.parent / "acceptance-cases.json"
TESTS = Path("WebApi.Tests/AcceptanceTests")
BINDINGS = TESTS / "GeneratedAcceptanceTest.cs"
GENERATOR = SKILLS / "generate-acceptance-tests/scripts/generate.py"
STAGING = Path("acceptance-hook-output")
DOMAIN_STAMP = re.compile(r"^<!-- specifications-sha256: .*? -->\s*$", re.MULTILINE)
GENERATED_PATHS = (DOMAIN, ADAPTED, CATALOG, TESTS)
HEADS = "refs/heads/"
LEGACY_REVIEW_SUFFIX = "-review-specs"
REVIEW_BRANCH = re.compile(r"-[0-9a-f]{4,64}-review$")
TRACE_SETTING = os.environ.get("GIT_TRACE", "")
TRACE_PATH = TRACE_SETTING if TRACE_SETTING.startswith("/") else None
TRACE_FD = 2 if TRACE_SETTING.lower() in ("1", "2", "true") else None
if TRACE_SETTING in ("3", "4", "5", "6", "7", "8", "9"):
    try:
        os.fstat(int(TRACE_SETTING))
        TRACE_FD = int(TRACE_SETTING)
    except OSError:
        pass
TRACE_CHILD_FDS = (TRACE_FD,) if TRACE_FD is not None and TRACE_FD > 2 else ()


class WorkflowError(Exception):
    pass


def git_trace(method):
    if TRACE_FD is None and TRACE_PATH is None:
        return method

    def emit(event: str, details: str = "") -> None:
        timestamp = datetime.now().strftime("%H:%M:%S.%f")
        line = f"{timestamp} acceptance.py: trace: pid={os.getpid()} {event} {method.__qualname__}{details}\n"
        try:
            if TRACE_PATH is not None:
                with open(TRACE_PATH, "ab") as trace:
                    trace.write(line.encode("utf-8"))
            else:
                os.write(TRACE_FD, line.encode("utf-8"))
        except OSError:
            pass

    @wraps(method)
    def traced(*args, **kwargs):
        emit("enter")
        started = perf_counter()
        outcome = "return"
        try:
            return method(*args, **kwargs)
        except BaseException as error:
            outcome = f"raise={type(error).__name__}"
            raise
        finally:
            emit("exit", f" {outcome} elapsed_ms={(perf_counter() - started) * 1000:.3f}")

    return traced


@git_trace
def command(args, cwd: Path, *, env=None) -> bytes:
    result = subprocess.run(args, cwd=cwd, env=env, capture_output=True, pass_fds=TRACE_CHILD_FDS)
    if result.returncode:
        details = result.stderr.decode("utf-8", errors="replace").strip()
        raise WorkflowError(f"{shlex.join(str(arg) for arg in args)}: {details or result.returncode}")
    return result.stdout


class Repository:
    @git_trace
    def __init__(self, root: Path, env: dict[str, str]):
        self.root = root
        self.env = env

    @git_trace
    def git(self, *args) -> bytes:
        return command(["git", "-c", "core.fsmonitor=false", *args], self.root, env=self.env)

    @git_trace
    def ref(self, name: str = "HEAD") -> str:
        return self.git("rev-parse", "--verify", name).decode().strip()

    @git_trace
    def optional_ref(self, name: str) -> str | None:
        result = subprocess.run(["git", "rev-parse", "--verify", "--quiet", name],
                                cwd=self.root, env=self.env, capture_output=True, pass_fds=TRACE_CHILD_FDS)
        if result.returncode == 1:
            return None
        if result.returncode:
            raise WorkflowError(result.stderr.decode("utf-8", errors="replace").strip())
        return result.stdout.decode().strip()

    @git_trace
    def head_name(self) -> str:
        return self.git("rev-parse", "--symbolic-full-name", "HEAD").decode().strip()

    @git_trace
    def git_path(self, path: str) -> Path:
        return self.root / os.fsdecode(self.git("rev-parse", "--git-path", path).rstrip(b"\n"))

    @git_trace
    def parents(self, commit: str) -> list[str]:
        return self.git("rev-list", "--parents", "-n", "1", commit).decode().split()[1:]

    @git_trace
    def ancestor(self, older: str, newer: str) -> bool:
        result = subprocess.run(["git", "merge-base", "--is-ancestor", older, newer],
                                cwd=self.root, env=self.env, capture_output=True, pass_fds=TRACE_CHILD_FDS)
        if result.returncode not in (0, 1):
            raise WorkflowError(result.stderr.decode("utf-8", errors="replace").strip())
        return result.returncode == 0

    @git_trace
    def checkout_of(self, branch: str) -> Path | None:
        for entry in self.git("worktree", "list", "--porcelain", "-z").split(b"\0\0"):
            fields = entry.split(b"\0")
            if b"branch " + os.fsencode(branch) in fields:
                return Path(os.fsdecode(fields[0].split(b" ", 1)[1])).resolve()
        return None


@git_trace
def changed_specifications(repo: Repository, parent: str, commit: str) -> bool:
    return bool(repo.git("diff", "--name-only", "--no-renames", parent, commit, "--", SPECIFICATIONS.as_posix()))


@git_trace
def operation_in_progress(repo: Repository) -> bool:
    states = ("MERGE_HEAD", "rebase-merge", "rebase-apply", "sequencer", "CHERRY_PICK_HEAD", "REVERT_HEAD")
    return any(repo.git_path(state).exists() for state in states)


@git_trace
def ordinary_commit(repo: Repository, commit: str) -> str | None:
    if operation_in_progress(repo):
        return None
    parents = repo.parents(commit)
    if len(parents) != 1:
        return None
    recent = repo.git("reflog", "-2", "--format=%H", "HEAD").decode().splitlines()
    return parents[0] if recent == [commit, parents[0]] else None


@git_trace
def run_skill(work: Repository, name: str, instructions: str, logs: Path, stream_output: bool) -> None:
    print(f"Приёмка: ${name}", flush=True)
    codex = os.environ.get("FITNESS_CODEX_BIN", "codex")
    args = [codex, "exec", "--ephemeral", "--sandbox", "workspace-write",
            "-c", "approval_policy=never", "--cd", str(work.root), "--color", "never", "-"]
    prompt = (
        f"Вызови скилл ${name} и прочитай {SKILLS / name / 'SKILL.md'}. "
        "Ты работаешь в изолированной копии, созданной локальным Git-хуком. "
        "Режим черновика: подготовь только текстовые файлы. "
        "Для проверки используй только локальные проверки файлов и штатный Python-генератор. "
        "Не запускай dotnet, Docker, тесты или приложение. Не подключайся к PostgreSQL и Redis "
        "и не проверяй их доступность. "
        "Используй только файлы текущей копии. Коммиты и публикацию выполняет хук. "
        f"{instructions}"
    )
    logfile = logs / f"{name}.log"
    with logfile.open("wb") as log, subprocess.Popen(
        args, cwd=work.root, env=work.env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT, pass_fds=TRACE_CHILD_FDS,
    ) as process:
        try:
            with process.stdin as stdin:
                stdin.write(prompt.encode("utf-8"))
        except BrokenPipeError:
            pass
        for chunk in iter(lambda: process.stdout.read1(8192), b""):
            log.write(chunk)
            log.flush()
            if stream_output:
                sys.stdout.buffer.write(chunk)
                sys.stdout.buffer.flush()
        status = process.wait()
    if status:
        raise WorkflowError(f"${name} завершился с кодом {status}. Журнал {logfile}")


@git_trace
def require_regular(path: Path) -> None:
    if path.is_symlink() or not path.is_file() or path.stat().st_size == 0:
        raise WorkflowError(f"Ожидался непустой обычный файл: {path}")


@git_trace
def generate(work: Repository, logs: Path, stream_output: bool) -> None:
    staging = work.root / STAGING
    staging.mkdir()
    (staging / "domain").mkdir()
    (staging / "adapted").mkdir()

    run_skill(work, "generate-domain-specification",
              f"Запиши доменный документ в {STAGING}/domain/domain.md. "
              "Перенос и добавление отпечатка выполнит хук. "
              f"Относительные ссылки рассчитывай от итогового расположения {DOMAIN}.",
              logs, stream_output)
    staged_domain = staging / "domain/domain.md"
    require_regular(staged_domain)
    domain = work.root / DOMAIN
    domain.parent.mkdir(parents=True, exist_ok=True)
    digest = command([sys.executable, GENERATOR, "source-digest"], work.root, env=work.env).decode().strip()
    content = DOMAIN_STAMP.sub("", staged_domain.read_text(encoding="utf-8")).rstrip()
    if not content:
        raise WorkflowError("Доменный документ пуст.")
    domain.write_text(f"{content}\n\n<!-- specifications-sha256: {digest} -->\n", encoding="utf-8")

    run_skill(work, "adapt-acceptance-specifications",
              f"Доменный документ уже находится в {DOMAIN}. Запиши адаптированное дерево в "
              f"{STAGING}/adapted/specifications/ и каталог в {STAGING}/adapted/acceptance-cases.json. "
              "Рассчитывай относительные ссылки от итогового расположения адаптированного дерева. "
              "Хук перенесёт выходы, рассчитает inputDigests и выполнит validate.",
              logs, stream_output)
    staged_specs = staging / "adapted/specifications"
    if staged_specs.is_symlink() or not staged_specs.is_dir() or any(path.is_symlink() for path in staged_specs.rglob("*")):
        raise WorkflowError(f"Ожидалось дерево обычных файлов: {staged_specs}")
    staged_catalog = staging / "adapted/acceptance-cases.json"
    require_regular(staged_catalog)
    catalog = json.loads(staged_catalog.read_text(encoding="utf-8"))
    if not isinstance(catalog, dict):
        raise WorkflowError("Каталог приёмки должен содержать JSON-объект.")
    adapted = work.root / ADAPTED
    if adapted.exists():
        shutil.rmtree(adapted)
    shutil.copytree(staged_specs, adapted)
    catalog["inputDigests"] = json.loads(command([sys.executable, GENERATOR, "fingerprints"], work.root, env=work.env))
    (work.root / CATALOG).write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    shutil.rmtree(staging)
    command([sys.executable, GENERATOR, "validate"], work.root, env=work.env)

    run_skill(work, "generate-acceptance-tests",
              "Каталог сценариев, доменный документ и адаптированные спецификации уже на штатных путях. "
              f"Запиши привязки и исходный код тестов в {TESTS}/. Выполни write и check из Python-генератора.",
              logs, stream_output)
    require_regular(work.root / BINDINGS)
    command([sys.executable, GENERATOR, "check"], work.root, env=work.env)


@git_trace
def stage_outputs(work: Repository) -> None:
    diff = work.git("diff", "--name-only", "--no-renames", "-z", "HEAD")
    untracked = work.git("ls-files", "--others", "--exclude-standard", "-z")
    changes = {Path(os.fsdecode(path)) for path in (diff + untracked).split(b"\0") if path}
    unexpected = sorted(path for path in changes if not any(path == root or root in path.parents for root in GENERATED_PATHS))
    if unexpected:
        raise WorkflowError("Скиллы изменили файлы вне выходных каталогов: " + ", ".join(map(str, unexpected)))
    work.git("add", "-A", "--", *(path.as_posix() for path in GENERATED_PATHS))


@git_trace
def current_source(repo: Repository, source: str, base: str) -> str | None:
    current = repo.ref(source)
    if not repo.ancestor(base, current):
        raise WorkflowError(f"Исходная ветка {source.removeprefix(HEADS)} больше не содержит {base[:7]}.")
    return None if changed_specifications(repo, base, current) else current


@git_trace
def prepare_review(repo: Repository, review: str, base: str) -> None:
    if repo.checkout_of(review) is not None:
        raise WorkflowError(f"Ветка {review.removeprefix(HEADS)} открыта в рабочем дереве.")
    previous = repo.optional_ref(review)
    if previous not in (None, base):
        raise WorkflowError(f"Ветка {review.removeprefix(HEADS)} уже указывает на другой коммит.")
    if previous is None:
        repo.git("update-ref", "-m", "acceptance: start review", review, base, "")


@git_trace
def import_commit(repo: Repository, work: Repository, commit: str) -> None:
    work.git("update-ref", "refs/heads/acceptance-output", commit)
    repo.git("fetch", "--no-tags", "--no-write-fetch-head", "--no-auto-maintenance",
             str(work.root), "refs/heads/acceptance-output")


@git_trace
def apply_merge(repo: Repository, source: str, before: str, merged: str) -> None:
    checkout = repo.checkout_of(source)
    if checkout is not None and checkout != repo.root:
        raise WorkflowError(f"Исходная ветка открыта в другом рабочем дереве: {checkout}")
    if repo.ref(source) != before:
        raise WorkflowError("В исходной ветке появился новый коммит. Повторите слияние.")
    if checkout is not None:
        if repo.head_name() != source:
            raise WorkflowError("Активная ветка изменилась во время слияния.")
        if operation_in_progress(repo):
            raise WorkflowError("В рабочем дереве уже выполняется другая операция Git. Повторите слияние после неё.")
        repo.git("read-tree", "-m", "-u", before, merged)
    try:
        repo.git("update-ref", "-m", "merge: acceptance review", source, merged, before)
    except WorkflowError:
        if checkout is not None and repo.head_name() == source:
            repo.git("read-tree", "-m", "-u", merged, before)
        raise


@git_trace
def merge_review(repo: Repository, work: Repository, source: str, review: str, base: str, draft: str) -> str | None:
    before = current_source(repo, source, base)
    if before is None:
        return None
    if repo.ancestor(draft, before):
        return before

    work.git("checkout", "--detach", before)
    work.git("merge", "--no-ff", "-m", f"Merge branch '{review.removeprefix(HEADS)}'", draft)
    merged = work.ref()
    import_commit(repo, work, merged)
    apply_merge(repo, source, before, merged)
    return merged


@git_trace
def isolated_checkout(repo: Repository, directory: str, base: str) -> Repository:
    workspace = Path(directory) / "repo"
    repo.git("clone", "--shared", "--no-checkout", "--", str(repo.root), str(workspace))
    name, email = repo.git("show", "-s", "--format=%cn%x00%ce", base).decode().strip().split("\0")
    env = {key: value for key, value in repo.env.items() if key not in ("GIT_AUTHOR_DATE", "GIT_COMMITTER_DATE")}
    work = Repository(workspace, env)
    work.git("config", "--local", "core.hooksPath", os.devnull)
    work.git("config", "--local", "user.name", name)
    work.git("config", "--local", "user.email", email)
    return work


@git_trace
def run_job(repo: Repository, base: str, source: str, review: str, logs: Path, stream_output: bool) -> None:
    if (logs / "done").exists():
        return
    if current_source(repo, source, base) is None:
        (logs / "done").write_text("superseded\n", encoding="utf-8")
        print("Приёмка пропущена: в исходной ветке уже есть более свежие спецификации.", flush=True)
        return

    with tempfile.TemporaryDirectory(prefix="fitness-acceptance-") as directory:
        work = isolated_checkout(repo, directory, base)
        draft_file = logs / "draft"
        if draft_file.is_file():
            draft = draft_file.read_text(encoding="utf-8").strip()
        else:
            prepare_review(repo, review, base)
            work.git("checkout", "-B", review.removeprefix(HEADS), base)
            print(f"Приёмка: {review.removeprefix(HEADS)} от {base[:7]}.", flush=True)
            generate(work, logs, stream_output)
            stage_outputs(work)
            work.git("commit", "--allow-empty", "-m", "драфт")
            draft = work.ref()
            if current_source(repo, source, base) is None:
                (logs / "done").write_text("superseded\n", encoding="utf-8")
                print("Во время генерации изменились спецификации. Результат устарел.", flush=True)
                return
            if repo.checkout_of(review) is not None:
                raise WorkflowError(f"Ветка {review.removeprefix(HEADS)} открыта в рабочем дереве.")
            import_commit(repo, work, draft)
            repo.git("update-ref", "-m", "acceptance: save draft", review, draft, base)
            draft_file.write_text(draft + "\n", encoding="utf-8")

        merged = merge_review(repo, work, source, review, base, draft)
    (logs / "done").write_text((merged or "superseded") + "\n", encoding="utf-8")
    if merged:
        print(f"Приёмка: драфт {draft[:7]} слит в {source.removeprefix(HEADS)} ({merged[:7]}).", flush=True)
    else:
        print(f"Приёмка: драфт {draft[:7]} сохранён. Спецификации уже изменились.", flush=True)


@git_trace
def review_ref(repo: Repository, source: str, base: str, logs: Path) -> str:
    stored = logs / "review"
    if stored.is_file():
        return stored.read_text(encoding="utf-8").strip()
    if (logs / "draft").is_file():
        return source + LEGACY_REVIEW_SUFFIX
    short = repo.git("rev-parse", "--short", base).decode().strip()
    review = f"{source}-{short}-review"
    stored.write_text(review + "\n", encoding="utf-8")
    return review


@git_trace
def run_pending(repo: Repository, base: str, *, stream_output: bool = False) -> None:
    logs = repo.git_path(f"acceptance-hook/{base}")
    source_file = logs / "source"
    if not source_file.is_file():
        raise WorkflowError(f"Для коммита {base[:7]} нет фоновой задачи приёмки.")
    source = source_file.read_text(encoding="utf-8").strip()
    branch_key = hashlib.sha256(source.encode("utf-8")).hexdigest()
    git_common = os.fsdecode(repo.git("rev-parse", "--path-format=absolute", "--git-common-dir").rstrip(b"\n"))
    local = Path(git_common) / "acceptance-hook/branches" / branch_key
    local.mkdir(parents=True, exist_ok=True)
    with (local / "lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        run_job(repo, base, source, review_ref(repo, source, base, logs), logs, stream_output)


@git_trace
def schedule(repo: Repository, base: str, source: str, *, foreground: bool) -> None:
    logs = repo.git_path(f"acceptance-hook/{base}")
    logs.mkdir(parents=True, exist_ok=True)
    source_file = logs / "source"
    if source_file.is_file() and source_file.read_text(encoding="utf-8").strip() != source:
        raise WorkflowError(f"Для {base[:7]} уже зарегистрирована приёмка из другой исходной ветки.")
    source_file.write_text(source + "\n", encoding="utf-8")
    if foreground:
        run_pending(repo, base, stream_output=True)
        return
    output = logs / "worker.log"
    with output.open("ab") as log:
        subprocess.Popen([sys.executable, str(Path(__file__).resolve()), "worker", base],
                         cwd=repo.root, env=repo.env, stdin=subprocess.DEVNULL,
                         stdout=log, stderr=log, start_new_session=True, pass_fds=TRACE_CHILD_FDS)
    print(f"Приёмка запущена в фоне для {base[:7]}. Журнал {output}", flush=True)


@git_trace
def main() -> int:
    parser = argparse.ArgumentParser(description="Фоновая генерация приёмочных тестов после коммита спецификаций")
    parser.add_argument("mode", choices=("after-commit", "worker", "retry"))
    parser.add_argument("commit", nargs="?")
    parser.add_argument("--foreground", action="store_true", help="Показывать вывод Codex при ручном запуске after-commit")
    args = parser.parse_args()
    root = Path(os.fsdecode(command(["git", "rev-parse", "--show-toplevel"], Path.cwd()).rstrip(b"\n"))).resolve()
    local_vars = command(["git", "rev-parse", "--local-env-vars"], root).decode().splitlines()
    repo = Repository(root, {key: value for key, value in os.environ.items() if key not in local_vars})
    base = repo.ref(args.commit or "HEAD")
    try:
        if args.mode == "after-commit":
            branch = repo.head_name()
            if branch.startswith(HEADS) and not branch.endswith(LEGACY_REVIEW_SUFFIX) and not REVIEW_BRANCH.search(branch):
                parent = ordinary_commit(repo, base)
                if parent is not None and changed_specifications(repo, parent, base):
                    schedule(repo, base, branch, foreground=args.foreground)
        else:
            run_pending(repo, base, stream_output=args.mode == "retry")
    except (OSError, ValueError, WorkflowError) as error:
        print(f"Приёмка остановлена: {error}", file=sys.stderr, flush=True)
        if repo.git_path(f"acceptance-hook/{base}/source").is_file():
            print(f"Повтор: python3 .githooks/acceptance.py retry {base}", file=sys.stderr, flush=True)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
