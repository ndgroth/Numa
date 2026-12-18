"""Resume a bounded local performance run and write its progress outside the package."""
import argparse
import concurrent.futures
import csv
from html import escape
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

ROOT = Path(__file__).resolve().parents[1]
DATA = Path(os.environ.get('Numa__Data__Path') or ROOT.with_name('NumaData')).resolve()
FLAGS = (subprocess.CREATE_NO_WINDOW | subprocess.BELOW_NORMAL_PRIORITY_CLASS) if os.name == 'nt' else 0


def progress_sheet(output, title, edition, data):
    live = data['state'] in ('starting', 'rendering', 'checking', 'pausing')
    reload = '<meta http-equiv="refresh" content="30">' if live else ''
    def numbers(values):
        return ', '.join(map(str, sorted(values)))
    active = numbers(data['active'])
    failed = numbers(data['failed'])
    audit = DATA/'local'/'reading-voices'/(data['book']+'-speech-audit.html')
    review = ''
    if audit.is_file():
        when = time.strftime('%d %b %H:%M', time.localtime(audit.stat().st_mtime))
        review = f'<p><a href="../../reading-voices/{audit.name}">Listen to flagged takes</a> · review from {when}</p>'
    if data['listenBack']:
        links = []
        for n in data['checked']:
            file = audit.with_name(f"{audit.stem}-listen-back-chapter-{n}.html")
            if file.is_file():
                links.append(f'<a href="../../reading-voices/{file.name}" aria-label="Review chapter {n}">{n}</a>')
        review += f'<p>Local speech recognition checked {len(links)} chapters.</p>'
        if links:
            review += '<p>Review by chapter<br>' + ' · '.join(links) + '</p>'
        full = audit.with_name(audit.stem+'-listen-back.html')
        if full.is_file():
            review += f'<a href="../../reading-voices/{full.name}">Compare transcripts and retakes</a>'
        if data['checkFailures']:
            review += '<p>Review incomplete for chapters ' + numbers(data['checkFailures']) + '.</p>'
    total = data['total']
    ready = data['ready']
    updated = time.strftime('%d %b %Y at %H:%M:%S', time.localtime(data['updated']))
    row = f'<p>Rendering chapters {active}</p>' if active else ''
    if failed:
        row += f'<p>Check production logs for chapters {failed}.</p>'
    page = f"""<!doctype html><html lang="en"><meta charset="utf-8">{reload}
<meta name="viewport" content="width=device-width, initial-scale=1"><title>{escape(title)} · Local speech production</title>
<style>body{{margin:8vh auto;padding:0 6vw;max-width:42rem;background:#fffaf0;color:#142738;font:1rem/1.6 system-ui}}
h1{{font:normal clamp(2.2rem,7vw,3rem) Georgia,serif;margin:.15em 0 .75em}}
header{{border-top:3px solid #142738;padding-top:1rem}}a{{color:#733723}}small{{font-size:.88rem}}
strong{{font-size:1.55rem;font-weight:600;font-variant-numeric:tabular-nums}}
progress{{width:100%;height:1.3rem;accent-color:#147469}}footer{{border-top:1px solid #aeb8bf;margin-top:2rem;padding-top:1rem}}
</style><header>Numa &nbsp; / &nbsp; Local speech production &nbsp; / &nbsp; {escape(edition)}</header>
<h1>{escape(title)}</h1><p>{data['state'].capitalize()} · {len(data['completed'])} of {data['chapters']} chapters complete</p>
<strong>{ready:,} of {total:,} takes ready</strong>
<progress aria-label="Prepared recordings" value="{ready}" max="{total}"></progress>
{row}<p>Each take can play in more than one passage. The reader can synthesize missing lines while you listen.</p>
{review}<footer><small>Updated {updated}. {'Refreshes every 30 seconds.' if live else ''}</small></footer></html>"""
    temp = output/'progress-html.tmp'
    temp.write_text(page, encoding='utf-8')
    temp.replace(output/'progress.html')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('edition', type=Path)
    parser.add_argument('--dll', type=Path, default=ROOT/'src/Numa.Web/bin/Debug/net11.0/Numa.Web.dll')
    parser.add_argument('--workers', type=int, choices=range(1, 5), default=2)
    parser.add_argument('--chapter', type=int, action='append', help='Limit to these chapters.')
    parser.add_argument('--plan', action='store_true', help='Report only, without synthesis.')
    parser.add_argument('--listen-back', action='store_true', help='Check spoken words and audition a retry for likely errors.')
    args = parser.parse_args()
    edition, dll = args.edition.resolve(strict=True), args.dll.resolve(strict=True)
    metadata = json.loads((edition/'book.json').read_text(encoding='utf-8-sig'))
    label = metadata['id'] + '-' + metadata['edition']
    if not all(c.isascii() and (c.isalnum() or c in '.-_') for c in label):
        raise ValueError('Unsafe book ID or edition.')
    output = DATA/'local'/'speech-production'/label
    output.mkdir(parents=True, exist_ok=True)
    command = ['dotnet', str(dll), '--prepare-speech', str(edition)]
    lock = (output/'production.lock').open('a+b')
    if os.name == 'nt':
        import msvcrt
        lock.seek(0)
        msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
    else:
        import fcntl
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    started = time.time()
    plan = subprocess.run([*command, '--list'], cwd=ROOT, capture_output=True,
                          creationflags=FLAGS, timeout=300, check=True)
    chapters = {}
    paths = {}
    # Older console builds can write an OEM-encoded speaker label even when
    # redirected. Only the ASCII status, chapter and content key are needed.
    for row in csv.reader(plan.stdout.decode('utf-8',errors='replace').splitlines(), delimiter='\t'):
        if len(row) != 6 or row[0] not in ('ready','missing'):
            continue
        chapter = int(row[1])
        if args.chapter and chapter not in args.chapter:
            continue
        filename = Path(row[5]).name
        if len(filename)!=68 or not filename.endswith('.wav') or any(c not in '0123456789abcdef' for c in filename[:-4]):
            raise ValueError('Unexpected performance key in the local render plan.')
        path = DATA/'local'/'reading-voices'/'performances'/filename[:2]/filename
        paths[path] = row[0] == 'ready'
        chapters.setdefault(chapter, set()).add(path)
    if not paths or min(chapters) < 1:
        raise ValueError('No matching numbered chapters to render.')
    missing = {p for p, ready in paths.items() if not ready}
    if args.plan:
        print(len(chapters), 'chapters,', len(paths), 'distinct takes,', len(missing), 'missing')
        return 0
    running, failed, finished = {}, [], []
    listening, checked, check_failures = {}, [], []
    def report(state):
        pending = sum(not p.is_file() for p in missing)
        data = dict(book=label, state=state, process=os.getpid(), started=started, updated=time.time(),
                    total=len(paths), ready=len(paths)-pending, initial=len(paths)-len(missing),
                    remaining=pending, workers=args.workers, chapters=len(chapters),
                    active=list(running.values()), completed=sorted(finished), failed=sorted(failed),
                    listenBack=args.listen_back, checking=list(listening.values()), checked=sorted(checked),
                    checkFailures=sorted(check_failures))
        temp = output/'progress.tmp'
        temp.write_text(json.dumps(data, indent=2), encoding='utf-8')
        try:
            temp.replace(output/'progress.json')
            progress_sheet(output,metadata['title'],metadata['edition'],data)
        except PermissionError:
            # A local viewer may briefly hold the report open on Windows.
            pass
        return pending
    def render(number):
        for attempt in range(2):
            if (output/'pause').exists() or shutil.disk_usage(output).free < 2 * 1024**3:
                return False
            with (output/f'chapter-{number:03}.log').open('ab') as log:
                result = subprocess.run([*command, '--chapter', str(number)], cwd=ROOT, stdout=log,
                                        stderr=subprocess.STDOUT, creationflags=FLAGS)
            if result.returncode == 0:
                return True
            if attempt == 0:
                time.sleep(3)
        return False

    review_log = output/'review.log'
    def review(recognize=False, chapter=None):
        audit = command + (['--listen-back','--retry','1'] if recognize else ['--audit'])
        if chapter is None and args.chapter and len(args.chapter)==1:
            chapter = args.chapter[0]
        if chapter is not None:
            audit.extend(['--chapter',str(chapter)])
        destination = output/f'listen-{chapter:03}.log' if recognize and chapter else review_log
        with destination.open('ab') as log:
            return subprocess.run(audit, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, creationflags=FLAGS).returncode

    queue = sorted(chapters, reverse=True)
    last_review = time.monotonic()
    report('starting')
    def unchecked():
        if not args.listen_back:
            return []
        return sorted(set(finished)-set(checked)-set(check_failures)-set(listening.values()))

    with concurrent.futures.ThreadPoolExecutor(max_workers=args.workers+int(args.listen_back)) as pool:
        while running or queue or listening or unchecked():
            paused = (output/'pause').exists() or shutil.disk_usage(output).free < 2 * 1024**3
            if paused and not running and not listening:
                report('paused')
                return 2
            while not paused and queue and len(running)<args.workers:
                n = queue.pop()
                if chapters[n].isdisjoint(missing):
                    finished.append(n)
                else:
                    running[pool.submit(render,n)] = n
            # One recognizer at a time. Process finished chapters first so
            # editors can audition the early takes while later ones render.
            if not paused and not listening and (waiting := unchecked()):
                listening[pool.submit(review,True,waiting[0])] = waiting[0]
            report('pausing' if paused else 'rendering' if running or queue else 'checking')
            done, _ = concurrent.futures.wait([*running,*listening],timeout=30,return_when=concurrent.futures.FIRST_COMPLETED)
            for future in done:
                if future in listening:
                    (checked if future.result()==0 else check_failures).append(listening.pop(future))
                else:
                    (finished if future.result() else failed).append(running.pop(future))
            if len(failed)>=3:
                queue.clear()
            if queue and not paused and time.monotonic()-last_review >= 1800:
                review()
                last_review = time.monotonic()
    left = report('checking')
    # Review scans the same edition. It is also useful after a partial run.
    result = review()
    if args.listen_back and not args.chapter:
        result |= review(True)
    state = 'incomplete' if failed or left else ('review failed' if result or check_failures else 'complete')
    report(state)
    print(state, output/'progress.json')
    return int(state!='complete')


if __name__ == '__main__':
    raise SystemExit(main())
