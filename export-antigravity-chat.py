#!/usr/bin/env python3
"""
Export a single Antigravity conversation to a Markdown handoff file
that other agents (Qoder / WorkBuddy / Codex) can read as context.

Usage:
  python export-antigravity-chat.py --list
  python export-antigravity-chat.py --search DesktopPet
  python export-antigravity-chat.py --id <conversation-id> [-o output.md]
  python export-antigravity-chat.py --latest [-o output.md]

Read-only: opens the source .db files with SQLite in read-only mode.
"""
import argparse, datetime, glob, os, re, sqlite3, sys

CONV_ROOT = os.path.join(os.path.expanduser('~'), '.gemini', 'antigravity', 'conversations')


def parse_args():
    p = argparse.ArgumentParser()
    g = p.add_mutually_exclusive_group(required=True)
    g.add_argument('--list', action='store_true')
    g.add_argument('--search')
    g.add_argument('--id')
    g.add_argument('--latest', action='store_true')
    p.add_argument('-o', '--output', default='')
    p.add_argument('--max-chars', type=int, default=0, help='0 = no limit')
    return p.parse_args()


def ro(uri_path):
    return sqlite3.connect('file:' + uri_path.replace('\\', '/') + '?mode=ro', uri=True)


def all_conversations():
    out = []
    for f in glob.glob(os.path.join(CONV_ROOT, '*.db')):
        cid = os.path.splitext(os.path.basename(f))[0]
        try:
            con = ro(f)
            meta = con.execute('SELECT trajectory_id, cascade_id, trajectory_type FROM trajectory_meta LIMIT 1').fetchone()
            n = con.execute('SELECT COUNT(*) FROM steps').fetchone()[0]
            con.close()
        except Exception:
            continue
        out.append({
            'id': cid,
            'traj': meta[0] if meta else '',
            'file': f,
            'mtime': os.path.getmtime(f),
            'steps': n,
        })
    out.sort(key=lambda x: x['mtime'], reverse=True)
    return out


def readable_runs(blob):
    seen = set()
    pat = re.compile(rb'(?:[\x20-\x7e]{4,}|(?:[\xe4-\xe9][\x80-\xbf]{2}){2,})')
    for m in pat.finditer(blob):
        s = m.group().decode('utf-8', 'ignore').strip()
        if len(s) < 4 or s in seen:
            continue
        if re.fullmatch(r'[0-9a-fA-F\-_]{16,}', s):
            continue
        if s.startswith(('b$', '$')):
            continue
        seen.add(s)
        yield s


SYSTEM_WORDS = {
    'self', 'research', 'browser', 'teamwork', 'identity', 'artifacts',
    'sessionID', 'guidelines', 'skills', 'subagents', 'flows', 'messaging',
    'chat', 'agent', 'user_rules', 'user_information', 'subagent_reminder',
    'communication_style', 'slash_commands', 'mcp_servers', 'featured_plugins',
    'native_swarm', 'swarm_pane', 'swarm_monitor', 'conversation_transcript',
    'agent_misalignment_response_generation', 'agent_misalignment_response',
    'DeepCoder', 'DeepInvestigator', 'image-generator', 'researcher',
    'general-purpose', 'Explore', 'Plan',
}
TOOL_NAMES = {
    'read_file', 'run_command', 'update_focus', 'write_file', 'edit_file',
    'search_web', 'list_plugin_accounts', 'manage_task', 'send_message',
    'schedule', 'invoke_subagent', 'define_subagent', 'manage_subagents',
    'run_workflow', 'search_marketplace', 'swarm_manage', 'ask_question',
}


def user_prompt(blob):
    runs = list(readable_runs(blob))
    picks = []
    for s in runs:
        if s.startswith('[') and '](' in s and 'http' in s:
            continue
        if s in SYSTEM_WORDS or s in TOOL_NAMES:
            continue
        if s.endswith('*'):
            continue
        if re.fullmatch(r'[a-z_]{3,}', s):
            continue
        if re.fullmatch(r'[0-9a-fA-F\-]{16,}', s):
            continue
        if any(k in s for k in ('conversation_transcript', 'max_generator', 'auto_run_safety', 'swarm_', 'tool_timestamp', 'force_invocation', 'empty_output')):
            continue
        if len(s) >= 3:
            picks.append(s)
    result = []
    for s in picks:
        if s not in result:
            result.append(s)
    return result[:4]


def extract(cid):
    path = os.path.join(CONV_ROOT, cid + '.db')
    if not os.path.exists(path):
        raise SystemExit('Conversation not found: ' + cid)
    con = ro(path)
    rows = con.execute('SELECT idx, step_type, step_payload FROM steps ORDER BY idx').fetchall()
    meta = con.execute('SELECT trajectory_id FROM trajectory_meta LIMIT 1').fetchone()
    con.close()

    out = []
    out.append('# Antigravity 对话导出')
    out.append('')
    out.append('- 对话 ID：`' + cid + '`')
    out.append('- 导出时间：' + datetime.datetime.now().strftime('%Y-%m-%d %H:%M:%S'))
    out.append('- 步骤数：' + str(len(rows)))
    out.append('')
    out.append('> 本文件由 export-antigravity-chat.py 生成，供其他 agent 作为上下文接手。')
    out.append('')
    out.append('---')
    out.append('')

    for idx, st, payload in rows:
        if not payload:
            continue
        runs = list(readable_runs(payload))

        if st == 14:
            out.append('## 用户请求')
            out.append('')
            for s in user_prompt(payload):
                out.append('- ' + s)
            out.append('')

        elif st == 15:
            thought = ''
            for s in runs:
                if re.fullmatch(r'[a-f0-9\-]{16,}', s):
                    continue
                if s.startswith(('FLs', 'b$', '$', '"$')):
                    continue
                if 'sessionID' in s or 'agent_misalignment' in s:
                    continue
                if s in SYSTEM_WORDS or s in TOOL_NAMES:
                    continue
                if s.startswith('{'):
                    continue
                if len(s) > 25:
                    thought = s
                    break
            if thought:
                out.append('### 助手思考 / 回复（步骤 ' + str(idx) + '）')
                out.append('')
                out.append(thought)
                out.append('')

        elif st == 132:
            for s in runs:
                if s.startswith('{') and 'CommandLine' in s:
                    out.append('**工具调用（run_command）**：')
                    out.append('')
                    out.append('```')
                    out.append(s)
                    out.append('```')
                    out.append('')
                    break
                if s in ('read_file', 'update_focus', 'write_file', 'edit_file', 'search_web'):
                    out.append('**工具调用**：' + s)
                    out.append('')
                    break

        elif st == 101:
            for s in runs:
                if s.startswith('[Message]'):
                    out.append('### 消息')
                    out.append('')
                    out.append(s)
                    out.append('')
                    break

    text = '\n'.join(out)
    return text


def main():
    a = parse_args()

    if a.list or a.search:
        rows = all_conversations()
        if a.search:
            q = a.search.lower()
            rows = [r for r in rows if q in r['id'].lower()]
        print('%-38s %-20s %6s %s' % ('ID', 'MODIFIED', 'STEPS', ''))
        for r in rows[:40]:
            ts = datetime.datetime.fromtimestamp(r['mtime']).strftime('%Y-%m-%d %H:%M')
            print('%-38s %-20s %6d' % (r['id'], ts, r['steps']))
        print('Total: %d' % len(rows))
        return

    if a.latest:
        rows = all_conversations()
        if not rows:
            raise SystemExit('No conversations found.')
        cid = rows[0]['id']
    else:
        cid = a.id

    text = extract(cid)
    if a.max_chars > 0:
        text = text[:a.max_chars]

    if a.output:
        with open(a.output, 'w', encoding='utf-8') as f:
            f.write(text)
        print('Exported to: ' + os.path.abspath(a.output))
        print('Size: %d bytes' % len(text.encode('utf-8')))
    else:
        print(text)


if __name__ == '__main__':
    main()
