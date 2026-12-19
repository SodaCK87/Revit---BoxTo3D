# -*- coding: utf-8 -*-
"""文件飄移守護：CLAUDE.md〈文件地圖〉、份量上限、記錄資料夾（一件一頁、依大項分資料夾）。

正本在 ~/.claude/skills/蘇-文件瘦身/scripts/check_docs.py，各專案複製一份進 git，
專案差異只寫在同目錄的 check_docs.json，本檔保持與正本一致（覆蓋即同步）。

用法：
    python -X utf8 check_docs.py                 # 檢查（含內建陽性對照）
    python -X utf8 check_docs.py index           # 重產記錄目錄頁
    python -X utf8 check_docs.py new 部署 "標題" --gist "一句話"
    python -X utf8 check_docs.py new 問題 "標題" --gist "一句話" --id ABC-07   # 缺陷頁
    python -X utf8 check_docs.py --root D:\\某專案  # 預設往上找第一個有 CLAUDE.md 的資料夾

退出碼：0＝全綠、1＝有紅、2＝陽性對照失效（守護本身壞了，綠燈不可信）。
"""
import argparse
import copy
import datetime as dt
import json
import re
import sys
from pathlib import Path

DEFAULTS = {
    "claude_md": "CLAUDE.md",
    "map_heading": "文件地圖",
    # 記錄資料夾一律叫 notes（或改走專案 wiki）；改名只留給記錄早就放在別處的既有專案相容，新專案不用
    "notes_dir": "notes",
    "notes_index": "index.md",
    # 要求列進文件地圖的文件；記錄頁與目錄頁另計
    "map_scope": ["*.md", "docs/**/*.md"],
    # .claude/worktrees：別的 session 開在 repo 裡的工作樹，是另一份檢出，不算這份的文件
    "exclude": [".git/**", "node_modules/**", ".venv/**", "**/fixtures/**", "**/.pytest_cache/**", ".claude/worktrees/**"],
    "map_cell_max": 80,
    "gist_max": 50,
    "max_lines": {"CLAUDE.md": 60, "*": 400, "note": 150},
    # 這些檔出現完整日期就紅：日期是記錄，該搬進記錄資料夾
    "no_dates": ["CLAUDE.md"],
    # 新 session 接續上一輪讀的那一節；每輪收尾改寫、不追加。設 null 關閉
    "handoff": {"file": "目標路線圖.md", "heading": "現在卡在哪", "max_lines": 15},
    # 有 id 的記錄頁（問題）狀態只准這幾種
    "statuses": ["🔴", "🟡", "✅", "⏸"],
    # 問題頁至少要有的節；其餘（原因、處置、證據）視需要加
    "issue_sections": ["症狀", "守著它的是什麼"],
    # 決策頁（notes/<decision_dir>/）：decision_since 當天起的新頁要有這幾節、status 必填，之前的舊頁不追溯。
    # status 第一個是現行、第二個是被翻案；被取代的頁不刪，跟取代它的那頁用 superseded_by／supersedes 互指
    "decision_dir": "決策",
    "decision_sections": ["沒選的做法", "守著它的是什麼"],
    "decision_statuses": ["採用", "被取代"],
    "decision_since": "2026-11-16",
    # 專案 wiki（外部原檔整理成的頁，照 Claude規則研究 那套縮減）：預設關，專案在 check_docs.json 設 wiki_dir 才驗；
    # 設了但資料夾不存在也整節不驗。頁型→子資料夾；index.md 手寫但要收齊每一頁；log.md 只往後加
    "wiki_dir": None,
    "wiki_types": {"rule": "rules", "source": "sources"},
    "wiki_required": ["type", "title", "created", "updated", "gist", "sources"],
    "wiki_sections": {"rule": ["出處"]},
    "wiki_log_actions": ["ingest", "query", "lint", "更正", "決定", "新增", "改寫"],
    # 這些檔裡的相對連結不驗：raw 是外部原檔、原貌不改（例如 GPT 寫的本機絕對路徑）
    "link_skip": ["raw/**"],
}

ID_RE = re.compile(r"[A-Z]{2,4}-\d{2,}")
WIKILINK_RE = re.compile(r"\[\[([^\]|\n]+?)(?:\|([^\]\n]+?))?\]\]")
LOG_HEAD_RE = re.compile(r"^## \[(20\d\d-\d\d-\d\d)\] (\S+) \| \S")

DATE_RE = re.compile(r"(?<!\d)20\d\d-\d\d-\d\d(?!\d)")
LINK_RE = re.compile(r"(?<![!`\\])\[[^\]]*\]\(([^)\s]+)\)")
FRONT_RE = re.compile(r"\A---\n(.*?)\n---\n", re.S)


# ---------- 讀取 ----------

def load_config(script_dir):
    cfg = copy.deepcopy(DEFAULTS)
    f = script_dir / "check_docs.json"
    if f.exists():
        user = json.loads(f.read_text(encoding="utf-8"))
        for k, v in user.items():
            if k == "max_lines":
                cfg[k].update(v)
            else:
                cfg[k] = v
    return cfg


def glob_re(p):
    # fnmatch 的 * 會跨 /，*.md 就變成全部；這裡 * 只配一層、**/ 配零到多層
    out, i = "", 0
    while i < len(p):
        if p.startswith("**/", i):
            out, i = out + "(?:.*/)?", i + 3
        elif p.startswith("**", i):
            out, i = out + ".*", i + 2
        elif p[i] == "*":
            out, i = out + "[^/]*", i + 1
        elif p[i] == "?":
            out, i = out + "[^/]", i + 1
        else:
            out, i = out + re.escape(p[i]), i + 1
    return re.compile(out + r"\Z")


def match_any(rel, patterns):
    return any(glob_re(p).match(rel) for p in patterns)


def load_project(root, cfg):
    """讀成 {相對路徑: 內容}，之後的檢查全是純函式，陽性對照才能在記憶體裡改壞。"""
    files = {}
    for p in root.rglob("*.md"):
        rel = p.relative_to(root).as_posix()
        if match_any(rel, cfg["exclude"]):
            continue
        files[rel] = p.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
    return files


# ---------- 記錄頁 ----------

def parse_front(text):
    m = FRONT_RE.match(text)
    if not m:
        return None
    meta = {}
    for line in m.group(1).splitlines():
        if ":" in line:
            k, v = line.split(":", 1)
            meta[k.strip()] = v.strip().strip("'\"")
    return meta


def note_pages(files, cfg):
    pre = cfg["notes_dir"].rstrip("/") + "/"
    idx = pre + cfg["notes_index"]
    return {k: v for k, v in files.items() if k.startswith(pre) and k != idx}


def render_index(files, cfg):
    pre = cfg["notes_dir"].rstrip("/") + "/"
    groups = {}
    for rel, text in note_pages(files, cfg).items():
        meta = parse_front(text) or {}
        parts = rel[len(pre):].split("/")
        cat = parts[0] if len(parts) > 1 else "（未分類）"
        label = " ".join(x for x in (meta.get("id", ""), meta.get("status", ""), meta.get("title", rel)) if x)
        groups.setdefault(cat, []).append((meta.get("date", ""), label, meta.get("gist", ""), rel[len(pre):]))
    out = ["# 記錄目錄", "", "<!-- check_docs.py index 產生，不要手改：改頁之後重產 -->", "",
           "一件事一頁，依大項分資料夾。查某件事先 Grep 本資料夾內文，不必從頭讀。", ""]
    for cat in sorted(groups):
        out += [f"## {cat}", ""]
        for date, title, gist, rel in sorted(groups[cat], key=lambda r: (r[0], r[1]), reverse=True):
            out.append(f"1. [{title}]({rel}) — {gist}（{date}）")
        out.append("")
    return "\n".join(out).rstrip("\n") + "\n"


# ---------- 檢查（純函式，回傳 [(代號, 訊息)]） ----------

def strip_fences(text):
    out, fence = [], False
    for line in text.split("\n"):
        if line.lstrip().startswith("```"):
            fence = not fence
            out.append("")
            continue
        out.append("" if fence else line)
    return out


def map_rows(files, cfg):
    """回傳 (有沒有這節, [(行號, 目標, 說明)])"""
    text = files.get(cfg["claude_md"])
    if text is None:
        return False, []
    lines = strip_fences(text)
    head = re.compile(r"^#{2,3}\s*" + re.escape(cfg["map_heading"]) + r"\s*$")
    start = next((i for i, l in enumerate(lines) if head.match(l)), None)
    if start is None:
        return False, []
    rows = []
    for i in range(start + 1, len(lines)):
        l = lines[i]
        if l.startswith("#"):
            break
        if not l.startswith("|") or re.match(r"^\|\s*:?-", l):
            continue
        cells = [c.strip() for c in l.strip().strip("|").split("|")]
        m = LINK_RE.search(cells[0]) if cells else None
        if m:
            rows.append((i + 1, m.group(1).split("#")[0], cells[1] if len(cells) > 1 else ""))
    return True, rows


def resolve(base_rel, target):
    parts = base_rel.split("/")[:-1]
    for seg in target.replace("\\", "/").split("/"):
        if seg in ("", "."):
            continue
        if seg == "..":
            if not parts:
                return None
            parts.pop()
        else:
            parts.append(seg)
    return "/".join(parts)


def page_refs(value):
    """frontmatter 裡的檔名：可帶可不帶 .md，supersedes 可以是 [a, b] 或逗號分隔。"""
    out = []
    for v in value.strip().strip("[]").split(","):
        v = v.strip().strip("'\"")
        if v:
            out.append(v if v.endswith(".md") else v + ".md")
    return out


def decision_fails(notes, cfg):
    """N7 新決策頁的必填節；N8 status 與翻案互指（被取代的頁不刪，兩頁要互相指得到）。"""
    fails = []
    dpre = cfg["notes_dir"].rstrip("/") + "/" + cfg["decision_dir"].strip("/") + "/"
    pages = {}
    for rel, text in notes.items():
        meta = parse_front(text)
        if rel.startswith(dpre) and "/" not in rel[len(dpre):] and meta is not None:
            pages[rel[len(dpre):]] = (rel, meta, text)
    adopt, replaced = cfg["decision_statuses"][:2]
    since = cfg["decision_since"]
    for name, (rel, meta, text) in sorted(pages.items()):
        date = meta.get("date", "")
        new = bool(re.fullmatch(r"20\d\d-\d\d-\d\d", date)) and date >= since
        if new:
            body = "\n".join(strip_fences(FRONT_RE.sub("", text, count=1)))
            heads = set(re.findall(r"^##\s+(.+?)\s*$", body, re.M))
            for sec in cfg["decision_sections"]:
                if sec not in heads:
                    fails.append(("N7", f"{rel} 決策頁缺「## {sec}」節（{since} 起的新頁才要）"))
        st = meta.get("status")
        if not st:
            if new:
                fails.append(("N8", f"{rel} 新決策頁要寫 status（{'／'.join(cfg['decision_statuses'])}）"))
            st = adopt  # 舊頁沒寫就當現行
        elif st not in cfg["decision_statuses"]:
            fails.append(("N8", f"{rel} 決策頁 status 只准 {'／'.join(cfg['decision_statuses'])}"))
        by = page_refs(meta.get("superseded_by", ""))
        if st == replaced:
            if len(by) != 1:
                fails.append(("N8", f"{rel} 是{replaced}就要寫一個 superseded_by: <取代它的那頁檔名>"))
            elif by[0] not in pages:
                fails.append(("N8", f"{rel} superseded_by 指到不存在的 {by[0]}"))
            elif name not in page_refs(pages[by[0]][1].get("supersedes", "")):
                fails.append(("N8", f"{pages[by[0]][0]} 要寫 supersedes: {name} 回指"))
        elif by:
            fails.append(("N8", f"{rel} status 是{st}卻寫了 superseded_by：被翻案就改成 {replaced}"))
        for old in page_refs(meta.get("supersedes", "")):
            o = pages.get(old)
            if o is None:
                fails.append(("N8", f"{rel} supersedes 指到不存在的 {old}：翻案時舊頁不刪，改 status: {replaced}"))
            elif o[1].get("status") != replaced or page_refs(o[1].get("superseded_by", "")) != [name]:
                fails.append(("N8", f"{o[0]} 要寫 status: {replaced} 與 superseded_by: {name} 回指"))
    return fails


def wiki_pre(cfg):
    return (cfg.get("wiki_dir") or "").strip("/") + "/" if cfg.get("wiki_dir") else None


def wiki_pages(files, cfg):
    """wiki 的頁（index.md、log.md 不算頁）。"""
    pre = wiki_pre(cfg)
    if not pre:
        return {}
    special = {pre + "index.md", pre + "log.md"}
    return {k: v for k, v in files.items() if k.startswith(pre) and k not in special}


def wiki_links(text):
    # fence 與行內 code 裡的 [[x]] 是寫法示範，不算連結
    body = re.sub(r"`[^`\n]*`", "", "\n".join(strip_fences(FRONT_RE.sub("", text, count=1))))
    return [m.group(1).strip() for m in WIKILINK_RE.finditer(body)]


def wiki_fails(files, cfg, there):
    """W1 frontmatter 與 sources 落地；W2 標題；W3 [[連結]] 斷鏈、沒連出、孤兒、slug 重複；
    W4 index 收齊；W5 log 格式與只往後加；W6 頁型必有的節。W7（地圖列 index）在 check_all 的 M 節。"""
    pre = wiki_pre(cfg)
    if not pre or not any(k.startswith(pre) for k in files):
        return []
    fails = []
    pages = wiki_pages(files, cfg)
    idx, log = pre + "index.md", pre + "log.md"
    slug_of = {rel: rel.rsplit("/", 1)[-1][:-3] for rel in pages}
    by_slug = {}
    for rel, s in slug_of.items():
        by_slug.setdefault(s, []).append(rel)
    for s, lst in sorted(by_slug.items()):
        if len(lst) > 1:
            fails.append(("W3", f"slug {s} 有 {len(lst)} 頁：" + "、".join(sorted(lst)) + "（[[連結]] 只認檔名）"))
    types = cfg["wiki_types"]
    for rel, text in sorted(pages.items()):
        meta = parse_front(text)
        if meta is None:
            fails.append(("W1", f"{rel} 缺 frontmatter（{'／'.join(cfg['wiki_required'])}）"))
            continue
        for k in cfg["wiki_required"]:
            if not meta.get(k) or meta.get(k) == "[]":
                fails.append(("W1", f"{rel} frontmatter 缺 {k}"))
        t = meta.get("type")
        sub = rel[len(pre):]
        if t and t not in types:
            fails.append(("W1", f"{rel} type {t!r} 不是認得的頁型（{'／'.join(types)}）"))
        elif t and (sub.count("/") != 1 or not sub.startswith(types[t] + "/")):
            fails.append(("W1", f"{rel} type {t} 該放 {pre}{types[t]}/ 底下一層"))
        for k in ("created", "updated"):
            if meta.get(k) and not re.fullmatch(r"20\d\d-\d\d-\d\d", meta[k]):
                fails.append(("W1", f"{rel} {k} 要寫成 YYYY-MM-DD"))
        if meta.get("created", "") > meta.get("updated", "9"):
            fails.append(("W1", f"{rel} updated 早於 created"))
        if len(meta.get("gist", "")) > cfg["gist_max"]:
            fails.append(("W1", f"{rel} gist 超過 {cfg['gist_max']} 字"))
        for src in meta.get("sources", "").strip("[]").split(","):
            src = src.strip().strip("'\"").replace("\\", "/")
            if src and not there(src):
                fails.append(("W1", f"{rel} sources 指到不存在的 {src}"))
        body = FRONT_RE.sub("", text, count=1)
        h1 = next((l for l in body.split("\n") if l.strip()), "")
        if meta.get("title") and h1 != "# " + meta["title"]:
            fails.append(("W2", f"{rel} 第一個標題要是「# {meta['title']}」"))
        heads = set(re.findall(r"^##\s+(.+?)\s*$", "\n".join(strip_fences(body)), re.M))
        for sec in cfg["wiki_sections"].get(t, []):
            if sec not in heads:
                fails.append(("W6", f"{rel} {t} 頁缺「## {sec}」節"))
    # 連結：每份 wiki 檔的 [[x]] 都要找得到頁；每頁至少一條連出、一條從別頁連入（index、log 不算）
    incoming = {s: set() for s in by_slug}
    for rel in sorted(k for k in files if k.startswith(pre)):
        targets = wiki_links(files[rel])
        for tgt in targets:
            if tgt not in by_slug:
                fails.append(("W3", f"{rel} 斷鏈 [[{tgt}]]：找不到那一頁"))
            elif rel in pages and tgt != slug_of[rel]:
                incoming[tgt].add(rel)
        if rel in pages and not targets:
            fails.append(("W3", f"{rel} 沒有任何 [[連結]] 連到別頁"))
    for s, src in sorted(incoming.items()):
        if not src:
            fails.append(("W3", f"{by_slug[s][0]} 是孤兒：沒有別頁連進來（index、log 不算）"))
    # index：手寫，但每一頁都要列到
    if idx not in files:
        fails.append(("W4", f"缺 {idx}：每一頁都要列在那裡"))
    else:
        listed = set(wiki_links(files[idx]))
        for s in sorted(set(by_slug) - listed):
            fails.append(("W4", f"{idx} 沒列 [[{s}]]"))
    # log：「## [YYYY-MM-DD] 動作 | 標題」，日期只往後
    text = files.get(log)
    if text is None:
        fails.append(("W5", f"缺 {log}"))
    else:
        lines = text.split("\n")
        if lines[0] != "# Wiki Log":
            fails.append(("W5", f"{log} 第一行要是「# Wiki Log」"))
        last, n = "", 0
        for i, line in enumerate(strip_fences(text), 1):
            if not line.startswith("## "):
                continue
            n += 1
            m = LOG_HEAD_RE.match(line)
            if not m:
                fails.append(("W5", f"{log}:{i} 標題要寫成「## [YYYY-MM-DD] 動作 | 標題」"))
                continue
            if m.group(2) not in cfg["wiki_log_actions"]:
                fails.append(("W5", f"{log}:{i} 動作 {m.group(2)} 不在 {'、'.join(cfg['wiki_log_actions'])}"))
            if m.group(1) < last:
                fails.append(("W5", f"{log}:{i} 日期 {m.group(1)} 比上一筆 {last} 早：log 只往後加"))
            last = max(last, m.group(1))
        if n == 0:
            fails.append(("W5", f"{log} 一筆紀錄都沒有"))
    return fails


def check_all(files, cfg, exists):
    """exists(rel) 判非 .md 的連結目標是否存在（.md 一律查 files，才改得壞）。"""
    fails = []
    cm = cfg["claude_md"]
    notes = note_pages(files, cfg)
    pre = cfg["notes_dir"].rstrip("/") + "/"
    idx = pre + cfg["notes_index"]
    wpages = wiki_pages(files, cfg)

    def there(rel):
        return rel in files if rel.endswith(".md") else exists(rel)

    # M 文件地圖
    has, rows = map_rows(files, cfg)
    if cm not in files:
        fails.append(("M1", f"找不到 {cm}"))
    elif not has:
        fails.append(("M1", f"{cm} 沒有「## {cfg['map_heading']}」節"))
    elif not rows:
        fails.append(("M1", f"〈{cfg['map_heading']}〉沒有任何「| [檔](路徑) | 只回答 |」列"))
    listed = set()
    for ln, target, desc in rows:
        rel = resolve(cm, target)
        if rel is None or not there(rel):
            fails.append(("M2", f"{cm}:{ln} 地圖指到不存在的 {target}"))
        if rel in listed:
            fails.append(("M5", f"{cm}:{ln} {target} 在地圖上列了兩次"))
        listed.add(rel)
        if not desc:
            fails.append(("M4", f"{cm}:{ln} {target} 沒寫「只回答」那欄"))
        elif len(desc) > cfg["map_cell_max"]:
            fails.append(("M4", f"{cm}:{ln} {target} 說明 {len(desc)} 字，上限 {cfg['map_cell_max']}：只寫它回答什麼，細節進該檔"))
    if has:
        for rel in sorted(files):
            if rel in (cm, idx) or rel in notes or not match_any(rel, cfg["map_scope"]):
                continue
            if rel not in listed:
                fails.append(("M3", f"{rel} 沒列進〈{cfg['map_heading']}〉"))
        if notes and idx not in listed:
            fails.append(("M3", f"有記錄頁但 {idx} 沒列進〈{cfg['map_heading']}〉"))
        if wpages and wiki_pre(cfg) + "index.md" not in listed:
            fails.append(("W7", f"有 wiki 頁但 {wiki_pre(cfg)}index.md 沒列進〈{cfg['map_heading']}〉"))

    # L 份量
    lim = cfg["max_lines"]
    for rel, text in files.items():
        if rel == idx:
            continue
        # 指名的路徑優先，例外只放寬那一頁，不必整批調 note
        named = next((v for k, v in lim.items() if k not in ("*", "note") and match_any(rel, [k])), None)
        cap = named if named is not None else lim.get("note", 150) if rel in notes or rel in wpages else lim.get("*", 400)
        n = text.count("\n") + (0 if text.endswith("\n") else 1)
        if n > cap:
            fails.append(("L1", f"{rel} {n} 行，上限 {cap}：把紀錄搬進 {pre}、規則壓成一句"))

    # R 記錄味：指定的文件不准有日期
    for rel in cfg["no_dates"]:
        for i, line in enumerate(strip_fences(files.get(rel, "")), 1):
            m = DATE_RE.search(line)
            if m:
                fails.append(("R1", f"{rel}:{i} 出現日期 {m.group(0)}：那是記錄，搬進 {pre}"))

    # H 上一輪交接：新 session 只靠這一節接手，缺了或寫成流水帳都紅
    ho = cfg.get("handoff")
    if ho:
        text = files.get(ho["file"])
        if text is None:
            fails.append(("H1", f"缺 {ho['file']}（〈{ho['heading']}〉是新 session 接續上一輪的入口）"))
        else:
            lines = strip_fences(text)
            head = re.compile(r"^#{2,3}\s*" + re.escape(ho["heading"]) + r"\s*$")
            s = next((i for i, l in enumerate(lines) if head.match(l)), None)
            if s is None:
                fails.append(("H1", f"{ho['file']} 沒有「## {ho['heading']}」節"))
            else:
                body = []
                for l in lines[s + 1:]:
                    if re.match(r"^#{1,3}\s", l):
                        break
                    body.append(l)
                body = [l for l in body if l.strip()]
                if not body:
                    fails.append(("H1", f"〈{ho['heading']}〉是空的：每輪收尾寫下一步從哪裡接"))
                elif len(body) > ho["max_lines"]:
                    fails.append(("H1", f"〈{ho['heading']}〉{len(body)} 行，上限 {ho['max_lines']}：改寫成現況，經過搬進記錄頁"))

    # N 記錄頁
    seen_ids = {}
    for rel, text in sorted(notes.items()):
        depth = rel[len(pre):].count("/")
        if depth != 1:
            fails.append(("N2", f"{rel} 要放在 {pre}<大項>/ 底下一層"))
        meta = parse_front(text)
        if meta is None:
            fails.append(("N1", f"{rel} 缺 frontmatter（title／date／gist）"))
            continue
        for k in ("title", "date", "gist"):
            if not meta.get(k):
                fails.append(("N1", f"{rel} frontmatter 缺 {k}"))
        if meta.get("date") and not re.fullmatch(r"20\d\d-\d\d-\d\d", meta["date"]):
            fails.append(("N1", f"{rel} date 要寫成 YYYY-MM-DD"))
        if len(meta.get("gist", "")) > cfg["gist_max"]:
            fails.append(("N1", f"{rel} gist 超過 {cfg['gist_max']} 字"))
        body = FRONT_RE.sub("", text, count=1)
        h1 = next((l for l in body.split("\n") if l.strip()), "")
        if meta.get("title") and h1 != "# " + meta["title"]:
            fails.append(("N3", f"{rel} 第一個標題要是「# {meta['title']}」"))
        if "id" in meta:
            if not ID_RE.fullmatch(meta["id"]):
                fails.append(("N5", f"{rel} id 要寫成 前綴-流水號（例 ABC-07）"))
            elif meta["id"] in seen_ids:
                fails.append(("N5", f"{rel} id {meta['id']} 跟 {seen_ids[meta['id']]} 重複：編號永不重用"))
            else:
                seen_ids[meta["id"]] = rel
            heads = set(re.findall(r"^##\s+(.+?)\s*$", "\n".join(strip_fences(body)), re.M))
            for sec in cfg["issue_sections"]:
                if sec not in heads:
                    fails.append(("N6", f"{rel} 問題頁缺「## {sec}」節"))
            if meta.get("status") not in cfg["statuses"]:
                fails.append(("N5", f"{rel} status 只准 {'／'.join(cfg['statuses'])}"))
    fails += decision_fails(notes, cfg)
    fails += wiki_fails(files, cfg, there)
    if notes:
        want = render_index(files, cfg)
        if files.get(idx) != want:
            fails.append(("N4", f"{idx} 跟記錄頁對不上：跑 check_docs.py index 重產"))

    # K 相對連結、T 表格欄數
    for rel, text in files.items():
        lines = strip_fences(text)
        for i, line in enumerate(lines, 1):
            if line.startswith("    "):
                continue
            for m in LINK_RE.finditer(re.sub(r"`[^`]*`", "", line)):
                t = m.group(1)
                if re.match(r"^[a-z][a-z0-9+.-]*:", t, re.I) or t.startswith("#"):
                    continue
                if match_any(rel, cfg["link_skip"]):
                    continue
                r = resolve(rel, t.split("#")[0])
                if r is None or not there(r):
                    fails.append(("K1", f"{rel}:{i} 連結指到不存在的 {t}"))
        width = None
        for i, line in enumerate(lines, 1):
            if line.startswith("|"):
                n = len(re.split(r"(?<!\\)\|", re.sub(r"`[^`]*`", "x", line.strip().strip("|"))))
                if width is None:
                    width = n
                elif n != width:
                    fails.append(("T1", f"{rel}:{i} 表格這列 {n} 欄、表頭 {width} 欄"))
            else:
                width = None
    return fails


# ---------- 陽性對照 ----------

def sample():
    cfg = copy.deepcopy(DEFAULTS)
    cfg["wiki_dir"] = "wiki"      # 樣本開 wiki 才驗得到 W 系列；預設關的那條另有對照
    page = "---\ntitle: '換成 uv 裝套件'\ndate: 2026-01-02\ngist: 'pip 在離線機裝不起來'\n---\n# 換成 uv 裝套件\n\n正文。\n"
    files = {
        "CLAUDE.md": "# 專案\n\n規則一句。\n\n## 文件地圖\n\n| 文件 | 只回答 |\n|---|---|\n"
                     "| [README.md](README.md) | 怎麼用 |\n| [目標路線圖.md](目標路線圖.md) | 下一步與不做的事 |\n"
                     "| [notes/index.md](notes/index.md) | 過去的決策與踩坑 |\n"
                     "| [wiki/index.md](wiki/index.md) | 規範頁目錄 |\n",
        "README.md": "# 說明\n\n見 [記錄](notes/index.md)。\n",
        "目標路線圖.md": "# 路線圖\n\n## 現在卡在哪\n\n1. 等同事回報。\n\n## 不做\n\n1. 雲端版。\n",
        "notes/環境/換成uv裝套件.md": page,
        "notes/問題/匯出亂碼.md": "---\ntitle: '匯出亂碼'\ndate: 2026-01-05\ngist: 'cp950 讀檔'\nid: ABC-01\nstatus: '🟡'\n---\n# 匯出亂碼\n\n## 症狀\n\n亂碼。\n\n## 守著它的是什麼\n\n還沒有。\n",
        # 決策頁：一組翻案（舊頁被取代、新頁回指），加一頁規則生效前的舊頁（沒 status、沒必填節）
        "notes/決策/改用SQLite.md": "---\ntitle: '改用 SQLite'\ndate: 2026-01-03\ngist: '單檔好備份'\nstatus: '被取代'\nsuperseded_by: 改用DuckDB.md\n---\n# 改用 SQLite\n\n舊理由。\n",
        "notes/決策/改用DuckDB.md": "---\ntitle: '改用 DuckDB'\ndate: 2026-11-20\ngist: '分析查詢快'\nstatus: '採用'\nsupersedes: 改用SQLite.md\n---\n# 改用 DuckDB\n\n理由。\n\n## 沒選的做法\n\n留在 SQLite。\n\n## 守著它的是什麼\n\n效能探針。\n",
        "notes/決策/用PowerShell寫.md": "---\ntitle: '用 PowerShell 寫'\ndate: 2026-01-01\ngist: '同事只有 PS 5.1'\n---\n# 用 PowerShell 寫\n\n理由。\n",
        # 專案 wiki：一頁規定、一頁來源，互相連；sources 指的 raw 檔在 SAMPLE_BIN
        "wiki/index.md": "# Wiki Index\n\n## 規定\n\n1. [[甲規定]] — x\n\n## 來源\n\n1. [[來源-甲]] — y\n",
        "wiki/log.md": "# Wiki Log\n\n## [2026-01-02] ingest | 甲規範\n\n1. 新增 [[甲規定]]\n",
        "wiki/rules/甲規定.md": WIKI_FRONT.format(t="rule", title="甲規定") + "# 甲規定\n\n本文，見 [[來源-甲]]。\n\n"
                               "## 出處\n\n甲 1.1。\n\n## 圖面判讀怎麼用\n\n排除用。\n",
        "wiki/sources/來源-甲.md": WIKI_FRONT.format(t="source", title="來源｜甲") + "# 來源｜甲\n\n收進 [[甲規定]]。\n",
    }
    files["notes/index.md"] = render_index(files, cfg)
    return files, cfg


WIKI_FRONT = "---\ntype: {t}\ntitle: '{title}'\ncreated: 2026-01-02\nupdated: 2026-01-02\ngist: '一句'\nsources: ['raw\\甲.pdf']\n---\n"
SAMPLE_BIN = {"raw/甲.pdf"}   # 陽性對照裡「磁碟上存在」的非 .md 檔


def mutations():
    """(預期代號, 改壞的方法)；每一條都要讓那個代號多出紅燈。"""
    def sub(rel, a, b):
        def f(fs, cfg):
            assert a in fs[rel], f"對照沒改到東西：{rel} 找不到 {a!r}"
            fs[rel] = fs[rel].replace(a, b, 1)
        return f

    def setv(rel, text):
        def f(fs, cfg):
            fs[rel] = text
        return f

    def delv(rel):
        def f(fs, cfg):
            del fs[rel]
        return f

    def cfgv(k, v):
        def f(fs, cfg):
            cfg[k] = v
        return f

    R = "wiki/rules/甲規定.md"

    return [
        ("M1", sub("CLAUDE.md", "## 文件地圖", "## 文件清單")),
        ("M2", sub("CLAUDE.md", "(README.md)", "(READ.md)")),
        ("M3", setv("docs/新文件.md", "# 新\n")),
        ("M4", sub("CLAUDE.md", "| 怎麼用 |", "| " + "很長" * 50 + " |")),
        ("M5", sub("CLAUDE.md", "| [notes/index.md](notes/index.md)", "| [README.md](README.md)")),
        ("L1", sub("README.md", "# 說明\n", "# 說明\n" + "x\n" * 500)),
        ("L1", sub("notes/環境/換成uv裝套件.md", "正文。\n", "x\n" * 160)),
        # 單頁例外只放寬那一頁
        ("!L1", lambda fs, cfg: (sub("notes/環境/換成uv裝套件.md", "正文。\n", "x\n" * 160)(fs, cfg),
                                 cfg["max_lines"].update({"notes/環境/換成uv裝套件.md": 200}))),
        ("R1", sub("CLAUDE.md", "規則一句。", "規則一句（2026-03-04 踩過）。")),
        ("N1", sub("notes/環境/換成uv裝套件.md", "gist: 'pip 在離線機裝不起來'\n", "")),
        ("N2", setv("notes/散頁.md", "---\ntitle: '散'\ndate: 2026-01-01\ngist: 'x'\n---\n# 散\n")),
        ("N3", sub("notes/環境/換成uv裝套件.md", "# 換成 uv", "# 改用 uv")),
        ("N4", sub("notes/環境/換成uv裝套件.md", "date: 2026-01-02", "date: 2026-01-03")),
        ("K1", sub("README.md", "(notes/index.md)", "(notes/目錄.md)")),
        ("T1", sub("CLAUDE.md", "| 怎麼用 |", "| 怎麼用 | 多一欄 |")),
        ("M1", delv("CLAUDE.md")),
        ("R1", cfgv("no_dates", ["CLAUDE.md", "notes/環境/換成uv裝套件.md"])),
        ("M3", setv("docs/子/深層.md", "# 深\n")),
        ("H1", sub("目標路線圖.md", "## 現在卡在哪", "## 現況")),
        ("H1", sub("目標路線圖.md", "1. 等同事回報。\n", "1. 等。\n" * 16)),
        ("H1", sub("目標路線圖.md", "1. 等同事回報。\n", "")),
        ("H1", delv("目標路線圖.md")),
        ("N5", sub("notes/問題/匯出亂碼.md", "status: '🟡'", "status: '修好了'")),
        ("N6", sub("notes/問題/匯出亂碼.md", "## 守著它的是什麼", "## 驗證")),
        # fence 裡的 ## 不算節
        ("N6", sub("notes/問題/匯出亂碼.md", "## 症狀\n", "```\n## 症狀\n```\n")),
        ("N5", setv("notes/問題/又一頁.md", "---\ntitle: '又'\ndate: 2026-01-06\ngist: 'x'\nid: ABC-01\nstatus: '🔴'\n---\n# 又\n")),
        # 「!」開頭是不該紅的：*.md 只配根目錄，範圍外的子資料夾不可被要求列進地圖
        ("!M3", setv("其他/x.md", "# x\n")),
        ("!K1", sub("README.md", "。\n", "。`[x](不存在.md)` 與 https://a.b/c\n")),
        # N7 新決策頁的必填節：當天起算新頁、前一天不追溯、fence 裡的不算、門檻可在 check_docs.json 改
        ("N7", sub("notes/決策/改用DuckDB.md", "## 沒選的做法", "## 其他做法")),
        ("N7", sub("notes/決策/改用DuckDB.md", "## 守著它的是什麼", "## 驗證")),
        ("N7", sub("notes/決策/改用DuckDB.md", "## 沒選的做法\n", "```\n## 沒選的做法\n```\n")),
        ("N7", sub("notes/決策/用PowerShell寫.md", "date: 2026-01-01", "date: 2026-11-16")),
        ("!N7", sub("notes/決策/用PowerShell寫.md", "date: 2026-01-01", "date: 2026-11-15")),
        ("!N7", lambda fs, cfg: (sub("notes/決策/改用DuckDB.md", "## 沒選的做法", "## 其他做法")(fs, cfg),
                                 cfg.update({"decision_since": "2026-12-01"}))),
        # N8 status 與翻案互指
        ("N8", sub("notes/決策/改用DuckDB.md", "status: '採用'\n", "")),
        ("N8", sub("notes/決策/改用DuckDB.md", "status: '採用'", "status: '保留'")),
        ("N8", sub("notes/決策/改用SQLite.md", "superseded_by: 改用DuckDB.md\n", "")),
        ("N8", sub("notes/決策/改用SQLite.md", "superseded_by: 改用DuckDB.md", "superseded_by: 不存在.md")),
        ("N8", sub("notes/決策/改用DuckDB.md", "supersedes: 改用SQLite.md\n", "")),
        ("N8", sub("notes/決策/改用SQLite.md", "status: '被取代'", "status: '採用'")),
        ("N8", delv("notes/決策/改用SQLite.md")),
        ("!N8", sub("notes/決策/改用SQLite.md", "superseded_by: 改用DuckDB.md", "superseded_by: 改用DuckDB")),
        # W 專案 wiki
        ("W1", sub(R, "gist: '一句'\n", "")),
        ("W1", sub(R, "type: rule", "type: source")),          # 頁型跟資料夾對不上
        ("W1", sub(R, "type: rule", "type: 雜項")),
        ("W1", sub(R, "raw\\甲.pdf", "raw\\乙.pdf")),           # sources 指到不存在的原檔
        ("W1", sub(R, "updated: 2026-01-02", "updated: 2025-12-31")),
        ("W1", setv("wiki/rules/無頭.md", "# 無頭\n\n見 [[甲規定]]。\n")),
        ("W2", sub(R, "# 甲規定\n", "# 甲的規定\n")),
        ("W3", sub(R, "[[來源-甲]]", "[[來源-乙]]")),             # 斷鏈
        ("W3", sub("wiki/index.md", "[[甲規定]]", "[[丙規定]]")),  # index 的斷鏈也算
        ("W3", sub("wiki/sources/來源-甲.md", "收進 [[甲規定]]。", "收進甲規定。")),  # 沒連出＋甲規定成孤兒
        ("W3", lambda fs, cfg: fs.update({"wiki/rules/乙規定.md": fs[R].replace("甲規定", "乙規定"),
                                          "wiki/index.md": fs["wiki/index.md"] + "1. [[乙規定]] — z\n"})),  # 只有 index 連進來
        ("W3", setv("wiki/sources/甲規定.md", WIKI_FRONT.format(t="source", title="甲規定") + "# 甲規定\n\n[[來源-甲]]\n")),  # slug 重複
        ("!W3", sub(R, "本文，見 [[來源-甲]]。", "本文，見 [[來源-甲|甲規範]]，`[[不存在]]` 是寫法示範。")),
        ("W4", sub("wiki/index.md", "1. [[甲規定]] — x\n", "")),
        ("W4", delv("wiki/index.md")),
        ("W5", sub("wiki/log.md", "# Wiki Log", "# 紀錄")),
        ("W5", sub("wiki/log.md", "## [2026-01-02] ingest | 甲規範", "## 2026-01-02 ingest 甲規範")),
        ("W5", sub("wiki/log.md", "] ingest |", "] 收檔 |")),
        ("W5", sub("wiki/log.md", "1. 新增 [[甲規定]]\n", "1. 新增 [[甲規定]]\n\n## [2026-01-01] 改寫 | 回頭改\n")),
        ("W5", delv("wiki/log.md")),
        ("W6", sub(R, "## 出處\n", "## 依據\n")),
        ("W6", lambda fs, cfg: cfg["wiki_sections"].update(rule=["出處", "圖面判讀怎麼用", "反例"])),  # 專案加的必有節
        # wiki 預設關：沒在 check_docs.json 設 wiki_dir，有 wiki 頁也不出聲
        ("!W1", lambda fs, cfg: cfg.update(wiki_dir=None) or fs.update({R: fs[R].replace("gist: '一句'\n", "")})),
        # raw 原檔裡的連結不驗；把 link_skip 清空就要紅
        ("!K1", setv("raw/外部.md", "# 外部\n\n[x](不存在.md)\n")),
        ("K1", lambda fs, cfg: fs.update({"raw/外部.md": "# 外部\n\n[x](不存在.md)\n"}) or cfg.update(link_skip=[])),
        ("W6", sub(R, "## 出處\n", "```\n## 出處\n```\n")),       # fence 裡的 ## 不算節
        ("W7", sub("CLAUDE.md", "| [wiki/index.md](wiki/index.md) | 規範頁目錄 |\n", "")),
        ("L1", sub(R, "排除用。\n", "x\n" * 160)),                 # wiki 頁跟記錄頁同一個上限
        # 沒有 wiki 資料夾的專案：W 整節不出聲
        ("!W1", lambda fs, cfg: [fs.pop(k) for k in [k for k in fs if k.startswith("wiki/")]]),
        ("!W7", lambda fs, cfg: [fs.pop(k) for k in [k for k in fs if k.startswith("wiki/")]]),
    ]


def self_test():
    files, cfg = sample()
    exists = lambda r: r in SAMPLE_BIN
    base = check_all(files, cfg, exists)
    errs = [f"樣本本身就有紅：{base}"] if base else []
    for code, mut in mutations():
        fs, c = copy.deepcopy(files), copy.deepcopy(cfg)
        try:
            mut(fs, c)
        except AssertionError as e:
            errs.append(str(e))
            continue
        got = {k for k, _ in check_all(fs, c, exists)}
        if code.startswith("!"):
            if code[1:] in got:
                errs.append(f"{code[1:]} 誤判了不該紅的情形")
        elif code not in got:
            errs.append(f"改壞 {code} 那條沒有變紅（得到 {sorted(got) or '全綠'}）")
    return errs


# ---------- 指令 ----------

def write_if_changed(path, text):
    """內容沒變就不寫：同步資料夾整批重寫會整批重傳。"""
    if path.exists() and path.read_text(encoding="utf-8-sig").replace("\r\n", "\n") == text:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(text.encode("utf-8"))
    return True


def find_root(start):
    """本檔放在專案任一層都行：往上找第一個有 CLAUDE.md 的資料夾。"""
    for d in [start, *start.parents]:
        if (d / "CLAUDE.md").exists():
            return d
    return None


def slug(title):
    s = re.sub(r"[^\w\-]+", "", title.replace(" ", ""))
    return s[:30] or "未命名"


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description="文件飄移守護")
    ap.add_argument("cmd", nargs="?", default="check", choices=["check", "index", "new"])
    ap.add_argument("category", nargs="?")
    ap.add_argument("title", nargs="?")
    ap.add_argument("--gist", default="")
    ap.add_argument("--id", help="問題頁的編號，例 ABC-07")
    ap.add_argument("--status", default="🔴")
    ap.add_argument("--root")
    a = ap.parse_args()

    here = Path(__file__).resolve().parent
    root = Path(a.root).resolve() if a.root else find_root(here)
    if root is None:
        sys.exit("往上找不到有 CLAUDE.md 的資料夾：用 --root 指定專案根")
    cfg = load_config(here)
    notes_root = root / cfg["notes_dir"]

    if a.cmd == "new":
        if not (a.category and a.title and a.gist):
            ap.error("new 要帶 大項、標題、--gist")
        p = notes_root / a.category / (slug(a.title) + ".md")
        if p.exists():
            sys.exit(f"已存在：{p}")
        extra = f"id: {a.id}\nstatus: '{a.status}'\n" if a.id else ""
        secs = "".join(f"## {s}\n\n\n" for s in cfg["issue_sections"]) if a.id else ""
        if a.category == cfg["decision_dir"] and not a.id:
            extra = f"status: '{cfg['decision_statuses'][0]}'\n"
            secs = "".join(f"## {s}\n\n\n" for s in cfg["decision_sections"])
        write_if_changed(p, f"---\ntitle: '{a.title}'\ndate: {dt.date.today()}\ngist: '{a.gist}'\n{extra}---\n# {a.title}\n\n{secs}")
        print(f"已建立 {p.relative_to(root).as_posix()}")
        a.cmd = "index"

    if a.cmd == "index":
        files = load_project(root, cfg)
        changed = write_if_changed(notes_root / cfg["notes_index"], render_index(files, cfg))
        print("目錄頁已重產" if changed else "目錄頁沒有變動")
        return 0

    errs = self_test()
    if errs:
        print("❌ 陽性對照失效，下面的綠燈不可信：")
        for e in errs:
            print("   ", e)
        return 2
    files = load_project(root, cfg)
    fails = check_all(files, cfg, lambda r: (root / r).exists())
    print(f"根目錄：{root}　文件 {len(files)} 份、記錄頁 {len(note_pages(files, cfg))} 頁、內建對照 {len(mutations())} 條通過")
    for code, msg in fails:
        print(f"🔴 {code} {msg}")
    print("🟢 全綠" if not fails else f"共 {len(fails)} 筆紅燈")
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
