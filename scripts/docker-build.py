"""Build from a portable tar context (also avoids BuildKit non-ASCII Windows path bugs)."""
import pathlib
import argparse
import subprocess
import tarfile
import tempfile

root = pathlib.Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--frontend', action='store_true', help='Build only the frontend image')
args = parser.parse_args()
targets = [] if args.frontend else [(root, [root / 'Dockerfile', root / 'src' / 'Workshop.Api'], ['workshop-planning-api', 'workshop-planning-migrate'])]
targets.append((root / 'frontend', [root / 'frontend'], ['workshop-planning-frontend']))
excluded = {'bin', 'obj', 'node_modules', 'dist', '.vite', '.git', '.env'}
for base, inputs, tags in targets:
    with tempfile.TemporaryDirectory(prefix="workshop-build-") as directory:
        context = pathlib.Path(directory) / "context.tar.gz"
        with tarfile.open(context, "w:gz", format=tarfile.USTAR_FORMAT) as archive:
            for source in inputs:
                for file in source.rglob('*') if source.is_dir() else [source]:
                    relative = file.relative_to(base)
                    if file.is_file() and not excluded.intersection(relative.parts):
                        archive.add(file, arcname=relative.as_posix())
        with context.open("rb") as stream:
            command = ['docker', 'build']
            for tag in tags:
                command.extend(['-t', tag])
            subprocess.run([*command, '-'], stdin=stream, cwd=directory, check=True)
