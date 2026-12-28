'use strict';
const $ = id => document.getElementById(id);
const NOMBRES = { cpu: 'Procesador', gpu: 'Placa de video', ram: 'Memoria', bat: 'Batería de la tablet' };
const AVISO = $('aviso').textContent;
let e; // lo último que confirmó la PC
let ocultas = []; // las medidas apagadas también conservan su lugar en la lista

// ---------- hablar con la PC ----------
async function pedir(ruta, cuerpo) {
  const r = await fetch('/editor/' + ruta, cuerpo === undefined ? {} : { method: 'POST', body: cuerpo instanceof Blob ? cuerpo : JSON.stringify(cuerpo) })
    .catch(() => { throw new Error('Botonera está cerrada. Volver a abrirla desde el escritorio.'); });
  if (r.status === 401) throw new Error('Botonera se reinició. Cerrar esta ventana y volver a abrirla desde el escritorio.');
  const d = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(d.error || 'No se pudo guardar.');
  return d;
}
let borrarAviso;
function avisar(texto, mal, deshacer) {
  clearTimeout(borrarAviso);
  $('aviso').textContent = texto;
  $('aviso').className = mal ? 'mal' : '';
  if (deshacer) {
    const b = document.createElement('button');
    b.textContent = 'Deshacer';
    b.onclick = deshacer;
    $('aviso').append(b);
  }
  if (!mal) borrarAviso = setTimeout(() => { $('aviso').textContent = AVISO; }, deshacer ? 8000 : 2500);
}

// Se muestra el cambio en el momento; si la PC lo rechaza, vuelve a lo anterior y dice por qué.
let turno = 0, cola = Promise.resolve();
function guardar(cambio, texto, deshacer) {
  const antes = e, mio = ++turno;
  e = { ...e, ...cambio };
  mostrar();
  const datos = { tema: e.tema, medidas: e.medidas, botones: e.botones.map(b => ({ nombre: b.nombre, abrir: b.abrir, argumentos: b.argumentos })) };
  cola = cola.then(async () => {
    try {
      const d = await pedir('guardar', datos);
      if (mio === turno) { e = d; mostrar(); avisar(texto || 'Guardado.', false, deshacer); }
    } catch (x) {
      if (mio === turno) { e = antes; mostrar(); }
      avisar(x.message, true);
    }
  });
}

// ---------- dibujar ----------
function mostrar() {
  document.documentElement.className = e.tema;
  document.querySelectorAll('[name=tema]').forEach(r => { r.checked = r.value === e.tema; });
  $('cuantos').textContent = e.botones.length + ' de ' + e.maximo;
  $('agregar').disabled = e.botones.length >= e.maximo;

  poner($('accesos'), e.botones, b => b.id + b.nombre + b.abrir, (li, b, i) => {
    const img = new Image(), t = document.createElement('input'), q = document.createElement('button');
    img.alt = '';
    if (b.id) img.src = '/icono/' + b.id; else img.style.visibility = 'hidden';
    t.type = 'text'; t.value = b.nombre; t.maxLength = 40; t.setAttribute('aria-label', 'Nombre de ' + b.nombre); t.title = b.abrir;
    t.onkeydown = k => { if (k.key === 'Enter') t.blur(); if (k.key === 'Escape') { t.value = b.nombre; t.blur(); } };
    t.onchange = () => {
      const n = t.value.trim(), j = lugar(li);
      if (!n) { t.value = b.nombre; return; }
      if (n !== b.nombre) guardar({ botones: e.botones.map((x, k) => k === j ? { ...x, nombre: n } : x) });
    };
    q.className = 'suave quitar'; q.textContent = 'Quitar'; q.setAttribute('aria-label', 'Quitar ' + b.nombre);
    q.onclick = () => {
      const j = lugar(li), previa = e.botones;
      guardar({ botones: previa.filter((x, k) => k !== j) }, b.nombre + ' ya no está.', () => guardar({ botones: previa }, 'Recuperado.'));
    };
    li.append(img, t, q);
  }, (de, a) => guardar({ botones: mover(e.botones, de, a) }));

  const todas = [...e.medidas];
  if (!ocultas.length) ocultas = e.todas.filter(m => !todas.includes(m)).map(m => [m, e.todas.length]);
  ocultas = ocultas.filter(([m]) => !todas.includes(m));
  ocultas.forEach(([m, donde]) => todas.splice(Math.min(donde, todas.length), 0, m));
  const visibles = todas.filter(m => m !== 'gpu' || e.grafica);
  poner($('medidas'), visibles, m => m + e.medidas.includes(m), (li, m) => {
    const l = document.createElement('label'), c = document.createElement('input');
    c.type = 'checkbox'; c.checked = e.medidas.includes(m);
    c.onchange = () => {
      if (!c.checked) ocultas.push([m, todas.indexOf(m)]);
      const si = todas.filter(x => x === m ? c.checked : e.medidas.includes(x));
      guardar({ medidas: si });
    };
    l.append(m === 'gpu' ? e.grafica : NOMBRES[m], c);
    li.append(l);
  }, (de, a) => {
    const nuevas = mover(visibles, de, a);
    ocultas = ocultas.map(([m, d]) => [m, nuevas.includes(m) ? nuevas.indexOf(m) : d]);
    if (!e.grafica && e.medidas.includes('gpu')) nuevas.push('gpu');
    guardar({ medidas: nuevas.filter(m => e.medidas.includes(m)) });
  });

  document.querySelectorAll('[name=modo]').forEach(r => { r.checked = r.value === e.pantalla; });

  document.querySelectorAll('[name=claude]').forEach(r => { r.checked = (r.value === 'si') === e.claude; r.disabled = !e.hayClaude; });
  document.querySelectorAll('[name=notificaciones]').forEach(r => { r.checked = (r.value === 'si') === e.notificaciones; });

  const caras = $('personajes'), firma = e.personajes.join();
  if (caras.dataset.firma !== firma) {
    caras.dataset.firma = firma;
    caras.textContent = '';
    ['', ...e.personajes].forEach(n => {
      const l = document.createElement('label'), r = document.createElement('input'), s = document.createElement('span');
      l.className = 'cara'; r.type = 'radio'; r.name = 'cara'; r.value = n;
      if (n) { const i = new Image(); i.src = '/personajes/' + n; i.alt = n; i.loading = 'lazy'; s.append(i); l.title = n; } else s.textContent = 'Ninguna';
      r.onchange = async () => {
        try { e = await pedir('personaje', { nombre: n }); avisar('Guardado.'); } catch (x) { avisar(x.message, true); }
        mostrar();
      };
      l.append(r, s);
      caras.append(l);
    });
  }
  caras.querySelectorAll('input').forEach(r => { r.checked = r.value === e.personaje; });
}

const lugar = li => [...li.parentNode.children].indexOf(li);
function mover(lista, de, a) { const l = [...lista]; l.splice(a, 0, l.splice(de, 1)[0]); return l; }

// Lista que se ordena arrastrando desde los puntos o con las flechas. Solo se rehace si cambió algo.
function poner(ul, datos, firma, llenar, alMover) {
  ul.alMover = alMover;
  const f = JSON.stringify(datos.map(firma));
  if (ul.dataset.firma === f) return;
  ul.dataset.firma = f;
  ul.textContent = '';
  datos.forEach((d, i) => {
    const li = document.createElement('li'), p = document.createElement('button');
    li.className = 'item';
    p.className = 'punto';
    p.setAttribute('aria-label', 'Mover ' + (d.nombre || NOMBRES[d]));
    p.onkeydown = k => {
      const j = lugar(li), a = j + ({ ArrowUp: -1, ArrowDown: 1 }[k.key] || 0);
      if (a === j || a < 0 || a >= ul.children.length) return;
      k.preventDefault();
      ul.alMover(j, a);
      ul.children[a].querySelector('.punto').focus();
    };
    p.onpointerdown = ev => arrastrar(ev, ul, li, p);
    li.append(p);
    llenar(li, d, i);
    ul.append(li);
  });
}
function arrastrar(ev, ul, li, p) {
  if (ev.button) return;
  ev.preventDefault();
  p.setPointerCapture(ev.pointerId);
  const de = lugar(li);
  let y0 = ev.clientY;
  li.classList.add('va');
  p.onpointermove = m => {
    for (const [vecino, lado] of [[li.previousElementSibling, -1], [li.nextElementSibling, 1]]) {
      if (!vecino) continue;
      const paso = Math.abs(vecino.offsetTop - li.offsetTop);
      if ((m.clientY - y0) * lado > paso / 2) { lado < 0 ? vecino.before(li) : vecino.after(li); y0 += paso * lado; p.setPointerCapture(ev.pointerId); break; }
    }
    li.style.transform = 'translateY(' + (m.clientY - y0) + 'px)';
  };
  p.onpointerup = p.onpointercancel = () => {
    p.onpointermove = p.onpointerup = p.onpointercancel = null;
    li.classList.remove('va');
    li.style.transform = '';
    const a = lugar(li);
    if (a === de) return;
    delete ul.dataset.firma;
    ul.alMover(de, a);
  };
}

// ---------- tema e imagen ----------
document.querySelectorAll('[name=tema]').forEach(r => { r.onchange = () => guardar({ tema: r.value }); });
$('subir').onclick = () => $('archivo').click();
$('carpeta').onclick = () => pedir('carpeta', {}).catch(x => avisar(x.message, true));
$('archivo').onchange = async () => {
  const f = $('archivo').files[0];
  $('archivo').value = '';
  if (!f) return;
  $('subir').disabled = true;
  try {
    // Se achica acá: a la tablet le llega una imagen liviana aunque la original pese mucho.
    const img = new Image(), url = URL.createObjectURL(f);
    img.src = url;
    await img.decode().catch(() => { throw new Error('No se pudo leer esa imagen.'); });
    const k = Math.min(1, 492 / img.naturalWidth, 612 / img.naturalHeight), c = document.createElement('canvas');
    c.width = Math.max(1, Math.round(img.naturalWidth * k)); c.height = Math.max(1, Math.round(img.naturalHeight * k));
    c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
    URL.revokeObjectURL(url);
    const b = await new Promise(s => c.toBlob(s, 'image/webp', .9));
    e = await pedir('imagen/' + encodeURIComponent(f.name.replace(/\.[^.]*$/, '')), b);
    mostrar();
    avisar('Imagen agregada.');
  } catch (x) { avisar(x.message, true); }
  $('subir').disabled = false;
};

// ---------- usar la PC desde la tablet ----------
document.querySelectorAll('[name=modo]').forEach(r => {
  r.onchange = async () => {
    try { e = await pedir('pantalla', { modo: r.value }); avisar('Guardado.'); } catch (x) { avisar(x.message, true); }
    mostrar();
  };
});

document.querySelectorAll('[name=claude]').forEach(r => {
  r.onchange = async () => {
    try { e = await pedir('claude', { activo: r.value }); avisar(e.claude ? 'Activado en Claude Code.' : 'Sacado de Claude Code.'); } catch (x) { avisar(x.message, true); }
    mostrar();
  };
});

document.querySelectorAll('[name=notificaciones]').forEach(r => {
  r.onchange = async () => {
    try { e = await pedir('notificaciones', { activo: r.value }); avisar(e.notificaciones ? 'Las notificaciones llegan a la tablet.' : 'Las notificaciones ya no llegan a la tablet.'); } catch (x) { avisar(x.message, true); }
    mostrar();
  };
});

// ---------- agregar accesos ----------
let programas;
function filtrar() {
  const t = $('buscar').value.trim().toLocaleLowerCase(), ul = $('programas');
  ul.textContent = '';
  if (!programas) { ul.innerHTML = '<p>Buscando los programas instalados</p>'; return; }
  const hay = programas.map((p, i) => [p, i]).filter(([p]) => p.nombre.toLocaleLowerCase().includes(t));
  if (!hay.length) { ul.innerHTML = '<p>Ningún programa se llama así. Se puede elegir con "Buscar un archivo".</p>'; return; }
  hay.forEach(([p, i]) => {
    const li = document.createElement('li'), b = document.createElement('button'), img = new Image(), s = document.createElement('span');
    img.loading = 'lazy'; img.alt = ''; img.src = '/editor/programas/' + i; img.onerror = () => { img.style.visibility = 'hidden'; };
    s.textContent = p.nombre;
    b.append(img, s);
    b.onclick = () => sumar(p);
    li.append(b);
    ul.append(li);
  });
}
function sumar(p) {
  $('elegir').close();
  if (e.botones.some(b => b.abrir === p.abrir)) { avisar(p.nombre + ' ya estaba en los accesos.'); return; }
  guardar({ botones: [...e.botones, { nombre: p.nombre, abrir: p.abrir, argumentos: '' }] }, p.nombre + ' agregado.');
}
$('agregar').onclick = async () => {
  $('buscar').value = '';
  $('elegir').showModal();
  filtrar();
  if (!programas) try { programas = await pedir('programas'); filtrar(); } catch (x) { $('elegir').close(); avisar(x.message, true); }
};
$('buscar').oninput = filtrar;
$('cerrar').onclick = () => $('elegir').close();
$('elegir').onclick = ev => { if (ev.target === $('elegir')) $('elegir').close(); };
$('examinar').onclick = async () => {
  $('examinar').disabled = true;
  try { const p = await pedir('examinar', {}); if (p) sumar(p); } catch (x) { avisar(x.message, true); }
  $('examinar').disabled = false;
};

// ---------- vista previa ----------
const marco = document.querySelector('.marco');
new ResizeObserver(() => { marco.firstElementChild.style.transform = 'scale(' + marco.clientWidth / 1024 + ')'; }).observe(marco);

async function cargar() {
  try { const d = await pedir('estado'); if (!document.querySelector('.va') && document.activeElement.type !== 'text') { e = d; mostrar(); } }
  catch (x) { avisar(x.message, true); }
}
addEventListener('focus', () => { cola = cola.then(cargar); }); // por si se cambió desde la tablet o en el archivo
cargar();
