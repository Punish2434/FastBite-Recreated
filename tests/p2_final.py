"""Isolated browser checks for compatibility, uploads, layout and concurrent requests."""
from p1 import app
from tempfile import TemporaryDirectory
from pathlib import Path
from types import SimpleNamespace
import os, shutil, sqlite3, subprocess

with TemporaryDirectory() as folder:
    root=Path(folder)
    web=root/'wwwroot'
    shutil.copytree('FastBite/wwwroot',web,ignore=shutil.ignore_patterns('uploads'))
    os.environ['ASPNETCORE_WEBROOT']=str(web)
    db=root/'test.db'
    with app(db,SimpleNamespace(server_address=('localhost',1)),demo=True,pickup=True) as url:
        with sqlite3.connect(db) as conn:
            shared='a'*32+'.png'
            (web/'uploads').mkdir(exist_ok=True)
            (web/'uploads'/shared).write_bytes(b'shared')
            conn.execute('UPDATE Restaurants SET ImageUrl=? WHERE Id IN (1,2)',('/uploads/'+shared,))
        result=subprocess.run(['node','tests/p2_final.cjs',url,str(web/'uploads')],stdout=subprocess.PIPE,text=True)
        print(result.stdout,end='')
        result.check_returncode()
        assert conn.execute('SELECT COUNT(*) FROM Orders').fetchone()==(1,)
        conn.close()
        print('PASS one persisted order after simultaneous checkout')
        # Include the database assertion above alongside the browser checks.
        count=1+sum(line.startswith('PASS ') for line in result.stdout.splitlines())
        readme=(Path(__file__).resolve().parents[1]/'README.md').read_text(encoding='utf-8')
        assert f'{count} अतिरिक्त P2' in readme
        assert f'{count} जाँचें' in readme.split('## अंतिम P2 जाँच')[-1]
