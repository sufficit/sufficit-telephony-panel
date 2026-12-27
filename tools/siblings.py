#!/usr/bin/env python3
"""Pin the sibling repositories this panel is compiled against.

The projects reference sibling checkouts by relative path (../sufficit-blazor-ui and others), so the result
of a build depends on what is checked out next to this repository. siblings.lock.json records the commit of
each sibling that the current panel commit was built and tested with.

  python3 tools/siblings.py check     exit 1 unless every sibling is at its pinned commit with a clean tree
  python3 tools/siblings.py update    rewrite the lock from the current checkouts (refuses a dirty tree)
  python3 tools/siblings.py list      print "<name> <commit> <scope>" for scripts and CI

A release build must pass `check`. Run `update` only after building and testing against the new commits.
"""
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LOCK = ROOT / 'siblings.lock.json'


def git(repository, *args):
    return subprocess.run(['git', '-C', str(repository), *args], check=True, capture_output=True, text=True).stdout.strip()


def load():
    return json.loads(LOCK.read_text())


def state(name):
    repository = ROOT.parent / name
    if not (repository / '.git').exists():
        return None, None
    return git(repository, 'rev-parse', 'HEAD'), bool(git(repository, 'status', '--porcelain', '--untracked-files=no'))


def check():
    problems = []
    for name, entry in load()['siblings'].items():
        commit, dirty = state(name)
        if commit is None:
            problems.append(f'{name}: checkout missing next to this repository')
        elif commit != entry['commit']:
            problems.append(f'{name}: at {commit[:12]}, pinned {entry["commit"][:12]}')
        elif dirty:
            problems.append(f'{name}: uncommitted changes to tracked files')
    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        print('Siblings differ from siblings.lock.json. Check out the pinned commits, or test and run '
              '"python3 tools/siblings.py update".', file=sys.stderr)
        return 1
    print(f'{len(load()["siblings"])} siblings match siblings.lock.json')
    return 0


def update():
    lock = load()
    for name, entry in lock['siblings'].items():
        commit, dirty = state(name)
        if commit is None or dirty:
            print(f'{name}: {"checkout missing" if commit is None else "uncommitted changes"}; lock not changed', file=sys.stderr)
            return 1
        entry['commit'] = commit
    LOCK.write_text(json.dumps(lock, indent=2) + '\n')
    print(f'siblings.lock.json updated ({len(lock["siblings"])} siblings)')
    return 0


def listing():
    for name, entry in load()['siblings'].items():
        print(name, entry['commit'], entry['scope'])
    return 0


if __name__ == '__main__':
    commands = {'check': check, 'update': update, 'list': listing}
    if len(sys.argv) != 2 or sys.argv[1] not in commands:
        print(__doc__, file=sys.stderr)
        sys.exit(2)
    sys.exit(commands[sys.argv[1]]())
