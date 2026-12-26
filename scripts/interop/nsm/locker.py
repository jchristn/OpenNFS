"""Holds, or tries once, an exclusive POSIX lock on a file.

locker.py hold <file> <ready-file>   takes the lock, creates <ready-file>, and keeps the lock until it is killed
locker.py try <file>                 prints GRANTED or REFUSED after one non-blocking attempt, and the seconds it took
"""
import errno
import fcntl
import os
import sys
import time

mode, path = sys.argv[1], sys.argv[2]
handle = os.open(path, os.O_RDWR | os.O_CREAT, 0o666)
start = time.time()
try:
    fcntl.lockf(handle, fcntl.LOCK_EX | fcntl.LOCK_NB, 10, 0)
except OSError as error:
    if error.errno not in (errno.EAGAIN, errno.EACCES):
        raise
    print("REFUSED %.0f" % (time.time() - start))
    sys.exit(0)

print("GRANTED %.0f" % (time.time() - start), flush=True)
if mode == "hold":
    open(sys.argv[3], "w").close()
    while True:
        time.sleep(1)
