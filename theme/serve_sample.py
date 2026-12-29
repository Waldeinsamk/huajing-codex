# 可选的固定样例测试服务。请求路径不参与文件名拼接，关闭后无后台服务。
from pathlib import Path
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
root=Path(__file__).resolve().parent
class Page(BaseHTTPRequestHandler):
    # 只允许本地测试使用的 HTML 和四套静态样式。
    def do_GET(self):
        files={'/':root/'fixture.html'}
        for name in ('night','day','full-night','full-day'):
            files['/'+name+'.css']=root.parent/'build'/(name+'.css')
        if self.path not in files:
            self.send_error(404)
            return
        payload=files[self.path].read_bytes()
        self.send_response(200)
        self.send_header('Cache-Control','no-store')
        self.send_header('Content-Type',('text/html' if self.path=='/' else 'text/css')+'; charset=utf-8')
        self.send_header('Content-Length',str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)
server=ThreadingHTTPServer(('127.0.0.1',0),Page)
print('http://127.0.0.1:%d/'%server.server_port,flush=True)
try: server.serve_forever()
except KeyboardInterrupt: pass
finally: server.server_close()
