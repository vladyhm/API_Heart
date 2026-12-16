import { test } from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID, createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';

const base = process.env.API_TEST_URL || 'http://127.0.0.1:15008';
const codigo = process.env.API_TEST_CODIGO;
const nombre = process.env.API_TEST_NOMBRE;
const obtener = path => fetch(base + path);

test('Swagger publica RAG-ZonaAzul con los dos endpoints', async () => {
  const res = await obtener('/swagger/RAG-ZonaAzul/swagger.json');
  assert.equal(res.status, 200);
  const doc = await res.json();
  assert.equal(doc.info.title, 'RAG-ZonaAzul');
  assert.deepEqual(Object.keys(doc.paths).sort(), [
    '/api/zona-azul/contactos/{codigo}',
    '/api/zona-azul/contactos/{codigo}/foto'
  ]);
});

test('el selector de Swagger incluye RAG-ZonaAzul y conserva Auth', async () => {
  const html = await (await obtener('/swagger/index.html')).text();
  assert.ok(html.includes('RAG-ZonaAzul'));
  assert.equal((await obtener('/swagger/Auth/swagger.json')).status, 200);
});

test('rechaza códigos inválidos y entradas SQL sin consultar otros usuarios', async () => {
  for (const codigo of ["' OR 1=1--", 'x'.repeat(129), 'con espacio', 'codigo\n']) {
    const res = await obtener('/api/zona-azul/contactos/' + encodeURIComponent(codigo));
    assert.equal(res.status, 400);
  }
});

test('códigos inexistentes devuelven 404 tanto en datos como en foto', async () => {
  const codigo = randomUUID();
  for (const sufijo of ['', '/foto']) {
    const res = await obtener(`/api/zona-azul/contactos/${codigo}${sufijo}`);
    assert.equal(res.status, 404);
    assert.ok(res.headers.get('cache-control').includes('no-store'));
  }
});

test('consulta el usuario real y entrega su fotografía desde el SP', { skip: !codigo }, async () => {
  const res = await obtener('/api/zona-azul/contactos/' + encodeURIComponent(codigo));
  assert.equal(res.status, 200);
  const usuario = await res.json();
  if (nombre) assert.equal(usuario.nombre, nombre);
  assert.deepEqual(Object.keys(usuario).sort(), ['nombre', 'telefono', 'correo', 'direccion', 'whatsapp', 'fotoUrl'].sort());
  assert.ok(res.headers.get('cache-control').includes('no-store'));
  assert.equal(usuario.fotoUrl, `/api/zona-azul/contactos/${codigo}/foto`);
  const foto = await obtener(usuario.fotoUrl);
  assert.equal(foto.status, 200);
  assert.match(foto.headers.get('content-type'), /^image\/(jpeg|png|webp)/);
  assert.equal(foto.headers.get('x-content-type-options'), 'nosniff');
  const bytes = Buffer.from(await foto.arrayBuffer());
  assert.ok(bytes.length > 0);
  if (process.env.API_TEST_FOTO) {
    const original = await readFile(process.env.API_TEST_FOTO);
    const hash = value => createHash('sha256').update(value).digest('hex');
    assert.equal(hash(bytes), hash(original));
  }
});
