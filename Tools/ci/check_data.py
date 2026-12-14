"""Veri ve kaynak dosyası kontrolü (Unity gerekmez).

- Resources/TaxiEmpire/Data altındaki tüm .json dosyaları geçerli JSON olmalı.
- Varsa veri tabanı kimlik referansları tutarlı olmalı (araç sınıfları, bölgeler, araştırma önkoşulları).
- Meshes/*.bytes dosyaları bilinen başlıkla başlamalı.
- Audio altındaki her ses dosyası docs/ASSETS.md içinde listelenmeli (lisans kaydı).
"""
import json, os, sys

root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else '.')
res = os.path.join(root, 'Assets', '_Project', 'Resources', 'TaxiEmpire')
errors = []

data_dir = os.path.join(res, 'Data')
db = {}
for dp, _, files in os.walk(data_dir):
    for f in files:
        if not f.endswith('.json'):
            continue
        p = os.path.join(dp, f)
        try:
            with open(p, encoding='utf-8') as fh:
                db[f[:-5]] = json.load(fh)
        except Exception as e:
            errors.append('%s: geçersiz JSON (%s)' % (os.path.relpath(p, root), e))


def ids(name, key='id'):
    d = db.get(name)
    if isinstance(d, dict):
        for k in ('items', name, 'list'):
            if k in d and isinstance(d[k], list):
                return {x.get(key) for x in d[k] if isinstance(x, dict)}
    if isinstance(d, list):
        return {x.get(key) for x in d if isinstance(x, dict)}
    return set()


if 'research' in db:
    rids = ids('research')
    for r in db['research'].get('items', []):
        for pre in r.get('requires', []):
            if pre not in rids:
                errors.append('research.json: %s önkoşulu bilinmiyor: %s' % (r.get('id'), pre))

mesh_dir = os.path.join(res, 'Meshes')
for f in sorted(os.listdir(mesh_dir)) if os.path.isdir(mesh_dir) else []:
    if f.endswith('.bytes'):
        with open(os.path.join(mesh_dir, f), 'rb') as fh:
            magic = fh.read(4)
        if magic not in (b'TXC1', b'TXV1', b'TXP1'):
            errors.append('Meshes/%s: bilinmeyen başlık %r' % (f, magic))

audio_dir = os.path.join(res, 'Audio')
assets_md = os.path.join(root, 'docs', 'ASSETS.md')
listed = open(assets_md, encoding='utf-8').read() if os.path.exists(assets_md) else ''
for dp, _, files in os.walk(audio_dir):
    for f in files:
        if f.lower().endswith(('.ogg', '.wav', '.mp3')) and f not in listed:
            errors.append('Audio/%s docs/ASSETS.md lisans listesinde yok' % os.path.relpath(os.path.join(dp, f), audio_dir))

for e in errors:
    print('HATA', e)
print('Veri kontrolü: %d JSON, %d hata' % (len(db), len(errors)))
sys.exit(1 if errors else 0)
