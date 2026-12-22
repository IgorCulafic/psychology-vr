"""Ask Windows to run a local AI process at full speed.

Windows gives programs without a visible window a lower speed class, which can
leave them on the slow cores of hybrid Intel processors. The AI services are
hidden, but the player is waiting for them. This only opts the given process out
of that power saving; priorities, core choices, other programs and Windows power
settings are unchanged, and it ends with the process.
"""
import ctypes
import json
import sys

PROCESS_SET_INFORMATION = 0x0200
PROCESS_POWER_THROTTLING = 4
EXECUTION_SPEED = 1


def request_full_speed(pid=None):
    """Return whether Windows accepted; a refusal keeps normal scheduling."""
    if sys.platform != 'win32':
        return False
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.restype = kernel.GetCurrentProcess.restype = ctypes.c_void_p
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    kernel.SetProcessInformation.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_ulong]
    handle = kernel.OpenProcess(PROCESS_SET_INFORMATION, False, pid) if pid else kernel.GetCurrentProcess()
    if not handle:
        return False
    try:
        # Version 1, control execution speed, throttling off.
        state = (ctypes.c_ulong * 3)(1, EXECUTION_SPEED, 0)
        return bool(kernel.SetProcessInformation(handle, PROCESS_POWER_THROTTLING, state, ctypes.sizeof(state)))
    finally:
        if pid:
            kernel.CloseHandle(handle)


if __name__ == '__main__':
    print(json.dumps({'event': 'full_speed', 'accepted': request_full_speed(int(sys.argv[1]))}))
