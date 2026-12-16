"""Local OAuth fixture and disposable P2 database. Run with python3 -B tests/p2.py."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit, parse_qs, urlencode
from p1 import app, TemporaryDirectory, Path, Thread, closing
import os, json, secrets, hashlib, base64, sqlite3, subprocess

class Provider(BaseHTTPRequestHandler):
    def log_message(self,*args): pass

    def reply(self, body):
        self.send_response(200)
        self.send_header('Content-Type','application/json')
        self.end_headers()
        self.wfile.write(json.dumps(body).encode())

    def do_GET(self):
        req=urlsplit(self.path)
        if req.path=='/user':
            assert self.headers['Authorization']=='Bearer fixture-token'
            return self.reply({'id':34567 if (db.parent/'alternate').exists() else 23456})
        if req.path!='/login/oauth/authorize': return self.send_error(404)
        q=parse_qs(req.query)
        assert q['client_id']==['fixture'] and q['code_challenge_method']==['S256']
        callback=q['redirect_uri'][0]
        assert callback==self.server.origin+'/signin-github'
        code=secrets.token_urlsafe()
        self.server.codes[code]=q['code_challenge'][0]
        self.send_response(302)
        self.send_header('Location',callback+'?'+urlencode(dict(code=code,state=q['state'][0])))
        self.end_headers()

    def do_POST(self):
        assert self.path=='/login/oauth/access_token'
        q=parse_qs(self.rfile.read(int(self.headers['Content-Length'])).decode())
        digest=hashlib.sha256(q['code_verifier'][0].encode()).digest()
        assert base64.urlsafe_b64encode(digest).decode().rstrip('=')==self.server.codes.pop(q['code'][0])
        self.reply(dict(access_token='fixture-token',token_type='bearer'))

with TemporaryDirectory() as folder, ThreadingHTTPServer(('127.0.0.1',0),Provider) as provider:
    db=Path(folder)/'test.db'
    provider.codes={}
    os.environ.update(GitHub__LocalProvider='http://127.0.0.1:'+str(provider.server_port),
                      GitHub__ClientId='fixture',GitHub__ClientSecret='fixture-only')
    Thread(target=provider.serve_forever,daemon=True).start()
    try:
        with app(db,provider,demo=True,pickup=True) as url:
            provider.origin=url
            with closing(sqlite3.connect(db)) as conn:
                uid=conn.execute("SELECT Id FROM AspNetUsers WHERE Email='customer@fastbite.local'").fetchone()[0]
                for user,status in [(uid,'Order Delivered'),('other','Order Delivered'),(uid,'Order Approved and Food is being Prepared')]:
                    conn.execute("""INSERT INTO Orders(UserId,RestaurantId,Status,CreatedUtc,Name,Phone,Address,
                      SubtotalInPaise,DiscountInPaise,CheckoutKey,Version)
                      VALUES (?,1,?,datetime('now'),'Sample','111','Street',200,0,?,0)""",(user,status,secrets.token_hex()))
                conn.execute("UPDATE Orders SET Email='customer@fastbite.local' WHERE UserId=?",(uid,))
                conn.execute('INSERT INTO CartItems(UserId,MenuItemId,Quantity) VALUES (?,1,2)',(uid,))
                conn.commit()
            subprocess.run(['node','tests/p2.cjs',url,str(db.parent/'alternate')],check=True)
            with closing(sqlite3.connect(db)) as conn:
                for table in ('AspNetUsers','AspNetUserLogins','AspNetUserTokens','AspNetUserRoles','CartItems'):
                    col='Id' if table=='AspNetUsers' else 'UserId'
                    assert conn.execute(f'SELECT COUNT(*) FROM {table} WHERE {col}=?',(uid,)).fetchone()[0]==0
                assert conn.execute("SELECT COUNT(*) FROM Orders WHERE Email IS NULL AND UserId='' AND Name='Deleted customer' AND Phone='' AND Address=''").fetchone()[0]==2
                assert conn.execute("SELECT Address FROM Orders WHERE UserId='other'").fetchone()==('Street',)
                assert not conn.execute('PRAGMA foreign_key_check').fetchall()
                print('PASS account cleanup, anonymization and isolation')
        with app(db,provider,demo=True,pickup=True):
            with closing(sqlite3.connect(db)) as conn:
                assert not conn.execute("SELECT 1 FROM AspNetUsers WHERE Email='customer@fastbite.local'").fetchone()
                assert conn.execute('SELECT COUNT(*) FROM Restaurants').fetchone()==(2,)
                print('PASS deleted demo account stays deleted after restart')
    finally:
        provider.shutdown()
