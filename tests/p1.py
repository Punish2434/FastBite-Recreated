"""Run from the project root after dotnet build. No remote mail or live databases."""
from contextlib import contextmanager, closing
from email import policy
from email.parser import BytesParser
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Thread
import os, re, socketserver, sqlite3, subprocess, time

class Mailbox(socketserver.StreamRequestHandler):
    def handle(self):
        self.wfile.write(b'220 localhost ready\r\n')
        while line := self.rfile.readline():
            verb = line.split()[0].upper()
            if verb == b'QUIT':
                self.wfile.write(b'221 bye\r\n')
                break
            if verb == b'DATA':
                self.wfile.write(b'354 send message\r\n')
                body = b''.join(iter_read(self.rfile))
                message = BytesParser(policy=policy.default).parsebytes(body)
                expected='updated@example.invalid' if 'ConfirmEmailChange' in message.get_content() else 'test@example.invalid'
                assert message['To'] == expected
                link = re.search(r'http://localhost:5080/Identity/Account/\S+',message.get_content())[0]
                with self.server.inbox.open('a') as f:
                    f.write(link+'\n')
            self.wfile.write(b'250 OK\r\n')

def iter_read(stream):
    while line := stream.readline():
        if line == b'.\r\n':
            return
        yield line

@contextmanager
def app(db, smtp, demo=False, invalid=False, pickup=False):
    config = dict(os.environ, ASPNETCORE_ENVIRONMENT='Development',
        ConnectionStrings__DefaultConnection='Data Source='+str(db),
        Mail__Host='127.0.0.1', Mail__Port=str(smtp.server_address[1]),
        Mail__Username='', Mail__Password='', Mail__From='app@example.invalid',
        Mail__PublicUrl='http://localhost:5080', SeedDemo=str(demo),
        Logging__LogLevel__Default='Information')
    if pickup:
        config.update(Mail__Host='', Mail__PickupDirectory=str(db.parent/'mail'))
    log = db.with_suffix('.log')
    with log.open('w') as output:
        proc = subprocess.Popen(['dotnet','bin/Debug/net8.0/FastBite.dll','--urls','http://127.0.0.1:0'],
            cwd='FastBite',env=config,stdout=output,stderr=subprocess.STDOUT)
        try:
            for _ in range(300):
                text=log.read_text()
                if invalid and 'Unrecognized FastBite schema' in text:
                    yield None
                    return
                match=re.search(r'Now listening on: (http://127.0.0.1:\d+)',text)
                if match and not invalid:
                    yield match[1]
                    return
                if proc.poll() is not None: break
                time.sleep(.1)
            raise AssertionError(text[-1500:])
        finally:
            if proc.poll() is None: proc.terminate()
            proc.wait(timeout=10)

def migration_checks(db,smtp):
    with closing(sqlite3.connect(db)) as conn:
        assert conn.execute('SELECT COUNT(*) FROM __EFMigrationsHistory').fetchone()[0]>=1
        conn.execute('DROP TABLE __EFMigrationsHistory')
        conn.commit()
        original=list(conn.iterdump())
    for _ in range(2):
        with app(db,smtp): pass
        with closing(sqlite3.connect(db)) as conn:
            assert conn.execute('SELECT COUNT(*) FROM __EFMigrationsHistory').fetchone()[0]>=1
            assert [line for line in conn.iterdump() if '__EFMigrationsHistory' not in line]==original
    print('PASS legacy schema adoption and restart preserve records',flush=True)
    with closing(sqlite3.connect(db)) as conn:
        conn.executescript('DROP TABLE __EFMigrationsHistory; CREATE TABLE unexpected(id INTEGER);')
        before=list(conn.iterdump())
    with app(db,smtp,invalid=True): pass
    with closing(sqlite3.connect(db)) as conn:
        assert before==list(conn.iterdump())
    print('PASS unknown schema refused without modification',flush=True)

if __name__=='__main__':
    with TemporaryDirectory() as folder, socketserver.ThreadingTCPServer(('127.0.0.1',0),Mailbox) as smtp:
        db=Path(folder)/'test.db'
        smtp.inbox=Path(folder)/'emails.txt'
        smtp.inbox.touch()
        Thread(target=smtp.serve_forever,daemon=True).start()
        try:
            with app(db,smtp,demo=True) as url:
                with closing(sqlite3.connect(db)) as conn:
                    conn.executescript("""
                    INSERT INTO Categories(Name) VALUES ('Pizza only'),('Unavailable');
                    UPDATE MenuItems SET CategoryId=2 WHERE RestaurantId=2;
                    UPDATE MenuItems SET CategoryId=3, IsAvailable=0 WHERE Id=2;
                    -- Tied timestamps, plus higher IDs with older timestamps.
                    WITH fixtures(n,day,state) AS (VALUES
                        (1,2,'Order Placed and Pending Confirmation at Restaurant'),
                        (2,2,'Order Placed and Pending Confirmation at Restaurant'),
                        (3,1,'Order Placed and  Pending Confirmation at Restaurant'),
                        (4,2,'Order Ready for Pickup'),(5,2,'Order Ready for Pickup'),
                        (6,1,'Order Picked by delivery Person'))
                    INSERT INTO Orders(Id,UserId,RestaurantId,Status,CreatedUtc,Name,Phone,Address,
                        SubtotalInPaise,DiscountInPaise,CheckoutKey,Version)
                    SELECT n,u.Id,1,state,'2026-01-0'||day||' 12:00:00','Test','1234567890','Test',
                        100,0,'tie-'||n,0 FROM fixtures CROSS JOIN AspNetUsers u
                    WHERE u.Email='customer@fastbite.local';
                    UPDATE Orders SET DeliveryPersonId=(SELECT Id FROM AspNetUsers WHERE Email='delivery@fastbite.local')
                    WHERE Id=6;
                    -- Simulate a failed Identity write only in this disposable database.
                    CREATE TRIGGER reject_lock BEFORE UPDATE ON AspNetUsers
                    WHEN OLD.Email='delivery@fastbite.local' AND NEW.LockoutEnd IS NOT NULL
                    BEGIN SELECT RAISE(IGNORE); END;
                    """)
                subprocess.run(['node','tests/p1.cjs',url,str(smtp.inbox)],check=True)
                with closing(sqlite3.connect(db)) as conn:
                    conn.execute('DROP TRIGGER reject_lock')
            with app(db,smtp,pickup=True) as url:
                import urllib.request, urllib.parse, http.cookiejar
                client=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
                path=url+'/Identity/Account/ForgotPassword'
                page=client.open(path).read().decode()
                token=re.search(r'name="__RequestVerificationToken"[^>]+value="([^"]+)"',page)[1]
                data=urllib.parse.urlencode(dict(Email='updated@example.invalid',__RequestVerificationToken=token))
                assert client.open(path,data.encode()).status==200
                files=list((db.parent/'mail').glob('*.eml'))
                assert len(files)==1
                assert 'ResetPassword' in BytesParser(policy=policy.default).parsebytes(files[0].read_bytes()).get_content()
                print('PASS local development email pickup',flush=True)
            with app(Path(folder)/'legacy.db',smtp,demo=True) as url:
                with closing(sqlite3.connect(Path(folder)/'legacy.db')) as conn:
                    conn.executescript("""
                    INSERT INTO Categories(Name) VALUES ('Appetizers');
                    UPDATE MenuItems SET CategoryId=2 WHERE Id=2;
                    """)
                subprocess.run(['node','tests/p1.cjs',url,str(smtp.inbox),'legacy'],check=True)
            migration_checks(db,smtp)
        finally:
            smtp.shutdown()
