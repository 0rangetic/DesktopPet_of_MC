#!/usr/bin/env python3
"""Local web UI for exporting a single Antigravity conversation."""
import importlib.util, json, os, sys, threading, webbrowser
from http.server import HTTPServer, BaseHTTPRequestHandler
from socketserver import ThreadingMixIn
from urllib.parse import urlparse, parse_qs, unquote

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location(
    'export_antigravity_chat', os.path.join(HERE, 'export-antigravity-chat.py'))
_exporter = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_exporter)
all_conversations = _exporter.all_conversations
extract = _exporter.extract

PORT = 8765
INDEX = os.path.join(HERE, 'chat-exporter.html')


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def _send(self, code, body, ctype='application/json; charset=utf-8', extra=None):
        if isinstance(body, str):
            body = body.encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', ctype)
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Cache-Control', 'no-store')
        if extra:
            for k, v in extra.items():
                self.send_header(k, v)
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        u = urlparse(self.path)
        path = u.path

        if path in ('/', '/index.html'):
            with open(INDEX, 'r', encoding='utf-8') as f:
                return self._send(200, f.read(), 'text/html; charset=utf-8')

        if path == '/api/conversations':
            q = parse_qs(u.query).get('q', [''])[0].strip().lower()
            rows = all_conversations()
            if q:
                rows = [r for r in rows if q in r['id'].lower()]
            data = [{
                'id': r['id'],
                'mtime': r['mtime'],
                'steps': r['steps'],
            } for r in rows]
            return self._send(200, json.dumps({'items': data}, ensure_ascii=False))

        if path.startswith('/api/conversation/'):
            cid = unquote(path[len('/api/conversation/'):])
            try:
                text = extract(cid)
                return self._send(200, json.dumps({'id': cid, 'markdown': text}, ensure_ascii=False))
            except SystemExit as e:
                return self._send(404, json.dumps({'error': str(e)}, ensure_ascii=False))
            except Exception as e:
                return self._send(500, json.dumps({'error': str(e)}, ensure_ascii=False))

        if path.startswith('/api/download/'):
            cid = unquote(path[len('/api/download/'):])
            try:
                text = extract(cid)
                name = 'antigravity-' + cid[:8] + '.md'
                return self._send(200, text, 'text/markdown; charset=utf-8',
                                  {'Content-Disposition': 'attachment; filename="' + name + '"'})
            except Exception as e:
                return self._send(500, str(e), 'text/plain; charset=utf-8')

        return self._send(404, json.dumps({'error': 'not found'}, ensure_ascii=False))


class Server(ThreadingMixIn, HTTPServer):
    daemon_threads = True


def main():
    url = 'http://127.0.0.1:%d' % PORT
    print('Antigravity Chat Exporter')
    print('Open: ' + url)
    print('Press Ctrl+C to stop.')
    threading.Timer(0.8, lambda: webbrowser.open(url)).start()
    Server(('127.0.0.1', PORT), Handler).serve_forever()


if __name__ == '__main__':
    main()
