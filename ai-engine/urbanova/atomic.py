"""Atomic file writes: a reader sees the old file or the new one, never a half-written file (S20 Step 2b)."""

from __future__ import annotations

import os
import tempfile
from pathlib import Path


def write_text_atomic(path: str | os.PathLike, text: str, encoding: str = "utf-8") -> None:
    """Write `text` to a temporary file in the same folder, flush it to disk, then rename it over `path`.

    os.replace is atomic on the same file system (Windows and POSIX), so a crash or a concurrent reader never sees a
    partial file. The temporary file is removed when anything fails before the rename."""
    target = Path(path)
    target.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=f".{target.name}.", suffix=".tmp", dir=target.parent)
    try:
        with os.fdopen(fd, "w", encoding=encoding) as fh:
            fh.write(text)
            fh.flush()
            os.fsync(fh.fileno())
        os.replace(tmp, target)
    except BaseException:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise
