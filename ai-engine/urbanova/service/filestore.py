"""Where the engine service puts analysis files (S20 Step 4): a local folder, or an S3-compatible bucket.

URBANOVA_FILESTORE=local (default): files under URBANOVA_FILESTORE_ROOT (default <data dir>/filestore).
URBANOVA_FILESTORE=s3: bucket URBANOVA_S3_BUCKET, optional URBANOVA_S3_ENDPOINT (S3-compatible stores) and
URBANOVA_S3_REGION; credentials only from the standard AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY environment variables
(boto3's default chain), never from files, requests or logs. The engine only writes under tenants/; the backend reads and
signs download links (backend task B5). ADR-004 is to record the final choice.
"""

from __future__ import annotations

import os
import re
import shutil
import tempfile
from pathlib import Path

KEY = re.compile(r"^tenants/[A-Za-z0-9_-]{1,64}/[A-Za-z0-9._/-]+$")


class FileStoreError(RuntimeError):
    """The store could not be reached or written; the service answers 503 not_ready (retryable)."""


def check_key(key: str) -> str:
    """Refuse anything but a relative key under tenants/ with plain segments: no '..', no backslash, no drive, no leading '/'."""
    if not isinstance(key, str) or "\\" in key or key.startswith("/") or ":" in key or not KEY.match(key):
        raise ValueError(f"Not a valid FileStore key: {key!r}")
    if any(part in ("", ".", "..") for part in key.split("/")):
        raise ValueError(f"Not a valid FileStore key: {key!r}")
    return key


class LocalFileStore:
    kind = "local"

    def __init__(self, root: str | os.PathLike):
        self.root = Path(root).resolve()

    def _path(self, key: str) -> Path:
        p = (self.root / check_key(key)).resolve()
        if self.root not in p.parents:
            raise ValueError(f"Key {key!r} leaves the store root.")
        return p

    def put(self, key: str, local_path: str | os.PathLike, media_type: str, sha256: str | None = None) -> None:
        target = self._path(key)
        try:
            target.parent.mkdir(parents=True, exist_ok=True)
            fd, tmp = tempfile.mkstemp(prefix=f".{target.name}.", suffix=".tmp", dir=target.parent)
            os.close(fd)
            try:
                shutil.copyfile(local_path, tmp)
                os.replace(tmp, target)  # readers see the old file or the whole new one
            except BaseException:
                Path(tmp).unlink(missing_ok=True)
                raise
        except OSError as exc:
            raise FileStoreError(f"Could not write to the local FileStore: {exc.strerror or exc}") from exc

    def exists(self, key: str) -> bool:
        return self._path(key).is_file()

    def delete_prefix(self, prefix: str) -> int:
        folder = self._path(prefix.rstrip("/"))
        if not folder.exists():
            return 0
        n = sum(1 for p in folder.rglob("*") if p.is_file())
        shutil.rmtree(folder, ignore_errors=True)
        return n

    def writable(self) -> tuple[bool, str]:
        try:
            self.root.mkdir(parents=True, exist_ok=True)
            probe = self.root / ".urbanova-probe"
            probe.write_text("ok", encoding="utf-8")
            probe.unlink()
            return True, "the local FileStore folder is writable"
        except OSError as exc:
            return False, f"the local FileStore folder is not writable: {exc.strerror or 'error'}"


class S3FileStore:
    kind = "s3"

    def __init__(self, bucket: str, endpoint: str | None = None, region: str | None = None, client=None):
        self.bucket = bucket
        if client is None:
            import boto3  # only needed for this store

            client = boto3.client("s3", endpoint_url=endpoint or None, region_name=region or None)
        self.client = client

    def put(self, key: str, local_path: str | os.PathLike, media_type: str, sha256: str | None = None) -> None:
        from botocore.exceptions import BotoCoreError, ClientError

        meta = {"sha256": sha256} if sha256 else {}
        try:
            with open(local_path, "rb") as fh:
                self.client.put_object(Bucket=self.bucket, Key=check_key(key), Body=fh, ContentType=media_type, Metadata=meta)
        except (BotoCoreError, ClientError, OSError) as exc:
            raise FileStoreError(f"Could not write to the S3 FileStore: {type(exc).__name__}") from exc

    def exists(self, key: str) -> bool:
        from botocore.exceptions import BotoCoreError, ClientError

        try:
            self.client.head_object(Bucket=self.bucket, Key=check_key(key))
            return True
        except ClientError:
            return False
        except BotoCoreError as exc:  # unreachable store: say so, do not pretend the file is missing
            raise FileStoreError(f"Could not reach the S3 FileStore: {type(exc).__name__}") from exc

    def delete_prefix(self, prefix: str) -> int:
        from botocore.exceptions import BotoCoreError, ClientError

        prefix = check_key(prefix.rstrip("/")) + "/"
        n = 0
        try:
            token = None
            while True:
                kw = {"Bucket": self.bucket, "Prefix": prefix, **({"ContinuationToken": token} if token else {})}
                page = self.client.list_objects_v2(**kw)
                keys = [{"Key": o["Key"]} for o in page.get("Contents", [])]
                if keys:
                    self.client.delete_objects(Bucket=self.bucket, Delete={"Objects": keys, "Quiet": True})
                    n += len(keys)
                if not page.get("IsTruncated"):
                    return n
                token = page.get("NextContinuationToken")
        except (BotoCoreError, ClientError) as exc:
            raise FileStoreError(f"Could not delete from the S3 FileStore: {type(exc).__name__}") from exc

    def writable(self) -> tuple[bool, str]:
        """Configuration only (no call): the bucket is set and credentials are present in the environment."""
        if not self.bucket:
            return False, "URBANOVA_S3_BUCKET is not set"
        if not (os.environ.get("AWS_ACCESS_KEY_ID") and os.environ.get("AWS_SECRET_ACCESS_KEY")):
            return False, "AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY are not set"
        return True, "S3 bucket and credentials are configured (not called)"


def from_env():
    """The store chosen by URBANOVA_FILESTORE (local | s3)."""
    kind = os.environ.get("URBANOVA_FILESTORE", "local").strip().lower()
    if kind == "s3":
        return S3FileStore(os.environ.get("URBANOVA_S3_BUCKET", ""), os.environ.get("URBANOVA_S3_ENDPOINT"), os.environ.get("URBANOVA_S3_REGION"))
    if kind != "local":
        raise ValueError("URBANOVA_FILESTORE must be 'local' or 's3'.")
    from ..settings import settings

    return LocalFileStore(os.environ.get("URBANOVA_FILESTORE_ROOT") or settings.data_dir / "filestore")
