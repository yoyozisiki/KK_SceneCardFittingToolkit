#!/usr/bin/env python3
"""导出任务监视器（随插件部署，点“开始导出”时由插件拉起）。

职责只有三件：
  1. 盯本机可用物理内存；低于门槛就写 action=memory_low，插件在**当前卡录完后**停在卡间；
  2. 停手后保存任务快照，重启游戏，再写 action=resume 让插件接着导；
  3. 导出任务结束（done / 用户取消）就自己退出。

插件侧契约见 src/Export/AutoExport.External.cs：
  kk_export_status.json  插件写：pid/state/reason/current/total/completed/scene/outputRoot/segRoot/restart
  kk_export_queue.txt    插件写：每行一张场景卡绝对路径
  kk_export_command.txt  本脚本写：action=memory_low | resume | cancel；resume 带 snapshot=
"""

from __future__ import annotations

import argparse
import ctypes
import json
import os
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULTS = {
    "memory_limit_gb": 3.0,
    "check_interval_sec": 2.0,
    "low_memory_hits": 2,
    "stop_wait_sec": 600,
    "restart_wait_sec": 300,
    "force_kill_after_sec": 8,
    "relaunch_delay_sec": 2.5,
    "launch_stuck_sec": 45,
    "launch_retries": 2,
    "restart_on_crash": True,
    "snapshot_dir": "",
    "log_file": "",
}

_LOG = None


def log(msg: str) -> None:
    line = f"[{datetime.now():%Y-%m-%d %H:%M:%S}] {msg}"
    if sys.stdout is not None:          # pythonw.exe 下 stdout 是 None
        try:
            print(line, flush=True)
        except Exception:
            pass
    if _LOG is not None:
        try:
            with open(_LOG, "a", encoding="utf-8") as f:
                f.write(line + "\n")
        except OSError:
            pass


class MEMORYSTATUSEX(ctypes.Structure):
    _fields_ = [
        ("dwLength", ctypes.c_ulong),
        ("dwMemoryLoad", ctypes.c_ulong),
        ("ullTotalPhys", ctypes.c_ulonglong),
        ("ullAvailPhys", ctypes.c_ulonglong),
        ("ullTotalPageFile", ctypes.c_ulonglong),
        ("ullAvailPageFile", ctypes.c_ulonglong),
        ("ullTotalVirtual", ctypes.c_ulonglong),
        ("ullAvailVirtual", ctypes.c_ulonglong),
        ("ullAvailExtendedVirtual", ctypes.c_ulonglong),
    ]


def avail_phys_gb() -> float | None:
    try:
        m = MEMORYSTATUSEX()
        m.dwLength = ctypes.sizeof(MEMORYSTATUSEX)
        if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m)):
            return None
        return m.ullAvailPhys / (1024 ** 3)
    except Exception:
        return None


def pid_alive(pid: int) -> bool:
    if not pid:
        return False
    k = ctypes.windll.kernel32
    h = k.OpenProcess(0x1000, False, int(pid))
    if not h:
        return False
    try:
        code = ctypes.c_ulong()
        if not k.GetExitCodeProcess(h, ctypes.byref(code)):
            return False
        return code.value == 259
    finally:
        k.CloseHandle(h)


def read_json(path: Path) -> dict | None:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
        return data if isinstance(data, dict) else None
    except Exception:
        return None


def chara_process_ids(image: str = "CharaStudio.exe") -> list[int]:
    """用 tasklist 找游戏进程，不依赖 psutil。"""
    try:
        out = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {image}", "/FO", "CSV", "/NH"],
                             stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, check=False).stdout
    except OSError:
        return []
    ids: list[int] = []
    for line in out.decode("mbcs", "ignore").splitlines():
        parts = [p.strip().strip('"') for p in line.split('","')]
        if len(parts) >= 2 and parts[0].lower() == image.lower():
            try:
                ids.append(int(parts[1]))
            except ValueError:
                pass
    return ids


def force_kill(pid: int) -> None:
    subprocess.run(["taskkill", "/PID", str(pid), "/F"],
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)


def read_queue(path: Path) -> list[str]:
    out: list[str] = []
    try:
        for line in path.read_text(encoding="utf-8").splitlines():
            s = line.strip()
            if s and not s.startswith("#") and Path(s).exists():
                out.append(s)
    except OSError:
        pass
    return out


class Watch:
    def __init__(self, cfg: dict, args: argparse.Namespace) -> None:
        self.cfg = cfg
        self.args = args
        self.status_path = Path(args.status)
        self.queue_path = Path(args.queue)
        self.command_path = Path(args.command)
        self.lock_path = Path(args.lock)
        self.game_pid = int(args.pid)
        self.exe = Path(args.exe)
        self.handled: set[str] = set()
        self.last_seq = -1
        self.flag_sent = False
        self.low_hits = 0
        self.crashed = False

    # ------------------------------------------------------------- 文件
    def send(self, fields: dict[str, str]) -> None:
        tmp = self.command_path.with_name(self.command_path.name + ".tmp")
        tmp.write_text("\n".join(f"{k}={v}" for k, v in fields.items()) + "\n", encoding="utf-8")
        os.replace(tmp, self.command_path)
        log("→ " + " ".join(f"{k}={v}" for k, v in fields.items()))

    def snapshot(self, st: dict, queue: list[str]) -> Path | None:
        if not queue:
            log("快照失败：队列为空，无法自动续导")
            return None
        snap_dir = Path(self.cfg["snapshot_dir"] or (self.status_path.parent / "kk_export_snapshots"))
        snap_dir.mkdir(parents=True, exist_ok=True)
        path = snap_dir / f"snapshot_{datetime.now():%Y%m%d_%H%M%S}_{st.get('pid', 0)}.txt"
        lines = [
            "# kk-export-snapshot v2",
            f"savedAt={datetime.now():%Y-%m-%d %H:%M:%S}",
            f"outputDir={st.get('outputRoot', '')}",
            f"completed={st.get('completed', 0)}/{st.get('total', 0)}",
        ]
        lines.extend(f"scene={s}" for s in queue)
        path.write_text("\n".join(lines) + "\n", encoding="utf-8")
        log(f"任务快照：{path}（{len(queue)} 张，已完成 {st.get('completed', 0)}/{st.get('total', 0)}）")
        return path

    # ------------------------------------------------------------- 主循环
    def run(self) -> int:
        log(f"监视开始：{self.status_path}（游戏 pid={self.game_pid}，门槛 {self.cfg['memory_limit_gb']} GB）")
        if not self.wait_first_status():
            log("等不到导出开始（插件状态没变成 running），退出")
            return 2

        while True:
            st = read_json(self.status_path)
            if st is None:
                time.sleep(self.cfg["check_interval_sec"])
                continue
            self.print_progress(st)

            state = st.get("state", "")
            reason = st.get("reason", "")
            pid = int(st.get("pid", 0) or 0)

            if pid and pid != self.game_pid:
                self.game_pid = pid
                self.flag_sent = False
                self.low_hits = 0

            # 任务结束
            if state == "done":
                log("导出任务已全部结束，监视退出")
                return 0
            if state == "stopped" and reason in ("cancel", ""):
                log(f"导出已停止（{reason or '用户取消'}），监视退出")
                return 0

            # 插件在卡间停手 → 重启续导
            if state == "stopped" and reason == "memory":
                key = f"{pid}:{st.get('segRoot')}:{st.get('completed')}"
                if key in self.handled:
                    time.sleep(1.0)
                    continue
                self.handled.add(key)
                if not self.restart_and_resume(st):
                    return 2
                continue

            # 游戏崩了 / 被关掉：兜底重启续导
            if state in ("running", "paused") and int(st.get("running", 0)) and not pid_alive(pid):
                if not self.cfg.get("restart_on_crash", True):
                    log("游戏进程已退出，restart_on_crash=false，退出")
                    return 0
                log("游戏进程意外退出，尝试快照后重启续导")
                if not self.restart_and_resume(st, already_dead=True):
                    return 2
                continue

            # 内存监控
            if state == "running" and not int(st.get("paused", 0)):
                avail = avail_phys_gb()
                limit = float(self.cfg["memory_limit_gb"])
                hits = int(self.cfg["low_memory_hits"])
                if avail is not None and avail < limit:
                    self.low_hits += 1
                    if self.low_hits <= hits:      # 报够了就别每 2 秒刷一行
                        log(f"可用内存 {avail:.2f} GB < {limit} GB（{self.low_hits}/{hits}）")
                    if self.low_hits >= hits and not self.flag_sent:
                        self.flag_sent = True
                        self.send({"action": "memory_low"})
                        log("已通知插件：当前卡录完后停在卡间")
                else:
                    self.low_hits = 0
            time.sleep(self.cfg["check_interval_sec"])

    def print_progress(self, st: dict) -> None:
        seq = st.get("seq", 0)
        if seq == self.last_seq:
            return
        self.last_seq = seq
        extra = []
        if st.get("reason"):
            extra.append(str(st["reason"]))
        if int(st.get("restart", 0)):
            extra.append("restart=1")
        suffix = f"（{'，'.join(extra)}）" if extra else ""
        log(f"{st.get('state')}{suffix} [{st.get('current')}/{st.get('total')}] "
            f"完成 {st.get('completed')} 失败 {st.get('failed')} 当前 {st.get('scene') or '-'}")

    def wait_first_status(self) -> bool:
        deadline = time.time() + 90
        while time.time() < deadline:
            st = read_json(self.status_path)
            if st and st.get("state") == "running" and pid_alive(int(st.get("pid", 0) or 0)):
                self.game_pid = int(st.get("pid", 0) or 0)
                return True
            time.sleep(1.0)
        return False

    # ------------------------------------------------------------- 重启
    def restart_and_resume(self, st: dict, already_dead: bool = False) -> bool:
        time.sleep(2.0)      # 让插件把收尾跑完
        queue = read_queue(self.queue_path)
        snap = self.snapshot(st, queue)
        if snap is None:
            return False

        old_pid = int(st.get("pid", 0) or 0)
        if not already_dead and old_pid and pid_alive(old_pid):
            self.kill_game(old_pid)

        if not self.exe.exists():
            log(f"找不到游戏 exe：{self.exe}")
            return False

        deadline = time.time() + float(self.cfg["restart_wait_sec"])
        retries = int(self.cfg["launch_retries"])
        new_pid = 0
        while True:
            self.launch_game()
            # 游戏正常起来：插件几秒内就会改写状态文件（带新 pid）
            new_pid = self.wait_new_pid(old_pid, min(deadline, time.time() + float(self.cfg["launch_stuck_sec"])))
            if new_pid or time.time() >= deadline or retries <= 0:
                break
            stuck = [p for p in chara_process_ids() if p != old_pid]
            if stuck:
                log(f"启动卡在 splash（pid={','.join(map(str, stuck))}），杀掉重来")
                for p in stuck:
                    force_kill(p)
            else:
                log("没看到游戏进程，重新启动一次")
            retries -= 1
            time.sleep(float(self.cfg["relaunch_delay_sec"]))

        if not new_pid:
            log("重启失败：没等到新实例写状态，清理卡住的进程")
            for p in chara_process_ids():
                if p != old_pid:
                    force_kill(p)
            return False

        self.game_pid = new_pid
        self.flag_sent = False
        self.low_hits = 0
        self.send({"action": "resume", "snapshot": str(snap)})

        deadline = time.time() + float(self.cfg["restart_wait_sec"])
        while time.time() < deadline:
            cur = read_json(self.status_path)
            if cur and int(cur.get("pid", 0) or 0) == new_pid:
                if cur.get("state") == "running":
                    log(f"续导已启动（pid={new_pid}）")
                    return True
                if cur.get("reason") == "resume_error":
                    log("续导失败（插件报 resume_error）")
                    return False
            time.sleep(1.0)
        log("等续导启动超时")
        return False

    def launch_game(self) -> None:
        log(f"启动游戏：{self.exe}")
        # 本进程是游戏拉起来的，环境里带着 Doorstop/BepInEx 启动时写进去的变量。
        # 原样传给新实例会让它卡在 splash（进程在、但不写日志），所以清掉再启动。
        drop = ("DOORSTOP_", "BEPINEX_", "MONO_")
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith(drop)}
        dropped = sorted(k for k in os.environ if k.upper().startswith(drop))
        if dropped:
            log("清掉继承的环境变量：" + ",".join(dropped))
        # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP：进程独立，Python 退出也不会被带走
        try:
            subprocess.Popen([str(self.exe)], cwd=str(self.exe.parent), env=env,
                             close_fds=True, stdin=subprocess.DEVNULL,
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                             creationflags=0x00000008 | 0x00000200)
        except OSError as exc:
            log(f"直接启动失败，改用 shell 启动：{exc}")
            os.startfile(str(self.exe))

    def wait_new_pid(self, old_pid: int, deadline: float) -> int:
        while time.time() < deadline:
            cur = read_json(self.status_path)
            if cur:
                pid = int(cur.get("pid", 0) or 0)
                if pid not in (0, old_pid) and cur.get("state") in ("idle", "running"):
                    return pid
            time.sleep(1.0)
        return 0

    def kill_game(self, pid: int) -> None:
        log(f"关闭游戏 pid={pid}")
        # 不能用 /T：Python 是游戏子进程，/T 会把自己一起杀掉
        subprocess.run(["taskkill", "/PID", str(pid)],
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
        deadline = time.time() + float(self.cfg["force_kill_after_sec"])
        while time.time() < deadline and pid_alive(pid):
            time.sleep(0.5)
        if pid_alive(pid):
            log("正常关闭超时，强制结束")
            force_kill(pid)
        # 必须等旧进程真的退干净再拉新的：强杀后 1 秒就重启，新实例会卡在 splash
        # （进程在、但不写 BepInEx 日志），所以这里多等一会儿
        deadline = time.time() + 15
        while time.time() < deadline and pid_alive(pid):
            time.sleep(0.3)
        time.sleep(float(self.cfg["relaunch_delay_sec"]))


def load_config(script_dir: Path) -> dict:
    cfg = dict(DEFAULTS)
    path = script_dir / "config.json"
    if path.exists():
        try:
            cfg.update(json.loads(path.read_text(encoding="utf-8")))
        except Exception as exc:
            log(f"config.json 读取失败，用默认值：{exc}")
    return cfg


def acquire_lock(path: Path) -> bool:
    """单实例：锁文件里是活着的 pid 就别再起一个。"""
    try:
        if path.exists():
            old = int(path.read_text(encoding="utf-8").strip() or 0)
            if old and old != os.getpid() and pid_alive(old):
                return False
        path.write_text(str(os.getpid()), encoding="utf-8")
        return True
    except Exception:
        return True


def release_lock(path: Path) -> None:
    try:
        if path.exists() and path.read_text(encoding="utf-8").strip() == str(os.getpid()):
            path.unlink()
    except Exception:
        pass


def main() -> int:
    global _LOG
    ap = argparse.ArgumentParser()
    ap.add_argument("--status", required=True)
    ap.add_argument("--queue", required=True)
    ap.add_argument("--command", required=True)
    ap.add_argument("--lock", required=True)
    ap.add_argument("--pid", type=int, required=True)
    ap.add_argument("--exe", required=True)
    ap.add_argument("--game-root", default="")
    ap.add_argument("--memory-limit-gb", type=float, default=None)
    args = ap.parse_args()

    cfg = load_config(HERE)
    cfg["log_file"] = cfg["log_file"] or str(Path(args.status).parent / "kk_export_watch.log")
    _LOG = cfg["log_file"]
    if args.memory_limit_gb is not None:
        cfg["memory_limit_gb"] = args.memory_limit_gb

    if not acquire_lock(Path(args.lock)):
        return 0
    try:
        return Watch(cfg, args).run()
    except Exception as exc:
        log(f"监视异常退出：{exc!r}")
        return 2
    finally:
        release_lock(Path(args.lock))


if __name__ == "__main__":
    sys.exit(main())
