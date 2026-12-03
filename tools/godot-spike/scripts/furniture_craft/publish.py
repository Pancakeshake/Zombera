"""Publish native furniture records without losing another selective bake's completed work."""
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import shutil
import tempfile


@contextmanager
def catalog_lock(output):
    # An OS-held lock survives interruption without a stale owner file in the game assets.
    name=hashlib.sha256(os.path.normcase(str(output.resolve())).encode()).hexdigest()
    with (Path(tempfile.gettempdir())/("zombera-furniture-"+name+".lock")).open("a+b") as lock:
        if os.name=="nt":
            import msvcrt
            if lock.tell()==0:
                lock.write(b"0");lock.flush()
            lock.seek(0)
            msvcrt.locking(lock.fileno(),msvcrt.LK_LOCK,1)
        else:
            import fcntl
            fcntl.flock(lock.fileno(),fcntl.LOCK_EX)
        yield


def publish(baked,output,updates,partial,labels):
    output.mkdir(parents=True,exist_ok=True)
    # Prepare complete files on the destination volume so a reader sees a complete old or new resource.
    with tempfile.TemporaryDirectory(prefix=".furniture-bake-",dir=output.parent) as tmp:
        files=Path(tmp)
        names=[key+".res" for key in updates]
        if labels:names.append("product_labels.res")
        for name in names:shutil.copyfile(baked/name,files/name)
        with catalog_lock(output):
            catalog=output/"pieces.json"
            records=json.loads(catalog.read_text()) if partial and catalog.exists() else {}
            records.update(updates)
            (files/"pieces.json").write_text(json.dumps(records,indent=2)+"\n")
            for name in names:os.replace(files/name,output/name)
            os.replace(files/"pieces.json",catalog)
