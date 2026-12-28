'use strict';
// Segunda hoja del panel (se llega deslizando) y pedidos de permiso de Claude Code, que aparecen encima de todo.
window.avisos = (function () {
  const $ = id => document.getElementById(id);
  const tablet = window.Tablet || null;
  const RESULTADO = { permitido: 'Permitido', rechazado: 'Rechazado', pc: 'Se contestó en la PC', vencido: 'Sin respuesta' };
  let version, lista = { pendientes: [], anteriores: [], notificaciones: [] }, mostrado = '', armado = false, enviando = false, sono = new Set();

  // ---------- hojas ----------
  function ir(n) {
    document.body.classList.toggle('en-avisos', n === 1);
    if (n === 1) $('tira').hidden = true;
    abiertas.clear(); // al salir, los mensajes vuelven a quedar ocultos
    pintarLista();
    [...$('hojas').children].forEach((b, i) => b.setAttribute('aria-current', i === n));
  }
  [...$('hojas').children].forEach((b, i) => { b.onclick = () => ir(i); });
  let empezo = null, deslizo = 0;
  document.addEventListener('pointerdown', e => {
    deslizo = 0; // un toque nuevo siempre vale, aunque el deslizamiento anterior no haya terminado en clic
    // Donde deslizar ya significa otra cosa, no cambia de hoja.
    empezo = e.target.closest && !e.target.closest('#volumen, #pc, #menu, #pedido') ? { x: e.clientX, y: e.clientY } : null;
  }, true);
  document.addEventListener('pointermove', e => {
    if (!empezo) return;
    const x = e.clientX - empezo.x, y = Math.abs(e.clientY - empezo.y);
    if (Math.abs(x) < 70 || Math.abs(x) < y * 1.8) return;
    empezo = null;
    deslizo = Date.now();
    ir(x < 0 ? 1 : 0);
  }, true);
  // Sin esto el navegador sigue con la inercia del gesto y se come el toque siguiente.
  document.addEventListener('touchmove', e => {
    const t = e.touches[0];
    if (e.cancelable && (deslizo || empezo && Math.abs(t.clientX - empezo.x) > Math.abs(t.clientY - empezo.y))) e.preventDefault();
  }, { passive: false, capture: true });
  document.addEventListener('pointerup', () => { if (deslizo) deslizo = Date.now(); empezo = null; }, true);
  // Deslizar arrancando sobre un botón no lo aprieta.
  document.addEventListener('click', e => {
    if (Date.now() - deslizo < 350) { e.stopPropagation(); e.preventDefault(); }
    deslizo = 0;
  }, true);

  // ---------- sonido ----------
  let audio;
  function sonar() {
    if (tablet && tablet.avisar) { tablet.avisar(); return; } // además devuelve el brillo
    try {
      audio = audio || new AudioContext();
      audio.resume();
      [[880, 0], [1318, .16]].forEach(([f, t]) => {
        const o = audio.createOscillator(), g = audio.createGain(), en = audio.currentTime + t;
        o.frequency.value = f;
        g.gain.setValueAtTime(.35, en);
        g.gain.exponentialRampToValueAtTime(.001, en + .5);
        o.connect(g).connect(audio.destination);
        o.start(en);
        o.stop(en + .5);
      });
    } catch (x) { /* sin sonido queda el destello */ }
  }

  // ---------- pedidos ----------
  const texto = $('textopedido');
  function revisar() {
    const p = lista.pendientes[0];
    if (!p) return;
    // Permitir recién se habilita cuando se pudo ver todo el pedido.
    const falta = texto.scrollHeight - texto.scrollTop - texto.clientHeight > 4;
    if (!falta) p.visto = true;
    $('permitir').disabled = enviando || !armado || !p.visto;
    $('permitir').textContent = p.visto ? 'Permitir' : 'Bajar para ver todo';
    $('rechazar').disabled = $('enlapc').disabled = enviando || !armado;
  }
  texto.addEventListener('scroll', revisar);
  addEventListener('resize', revisar);
  function pintarPedido() {
    const p = lista.pendientes[0];
    $('pedido').hidden = !p;
    if (!p) { mostrado = ''; return; }
    $('cuantospedidos').textContent = lista.pendientes.length > 1 ? 'Hay ' + lista.pendientes.length + ' pedidos' : '';
    if (mostrado === p.id) { revisar(); return; }
    mostrado = p.id;
    enviando = false;
    $('titulopedido').textContent = p.titulo;
    $('dondepedido').textContent = 'Claude Code, en ' + (p.carpeta || 'una carpeta sin nombre');
    texto.textContent = p.texto;
    texto.scrollTop = 0;
    $('notapedido').hidden = p.completo;
    $('permitir').hidden = !p.completo;
    // Aparece de golpe: un toque que ya venía en camino no contesta nada.
    armado = false;
    setTimeout(() => { armado = true; revisar(); }, 800);
    revisar();
    if (!sono.has(p.id)) {
      sono.add(p.id);
      sonar();
      $('pedido').classList.remove('llega');
      void $('pedido').offsetWidth;
      $('pedido').classList.add('llega');
    }
  }
  async function responder(que) {
    const p = lista.pendientes[0];
    if (!p || enviando || !armado || que === 'permitido' && !p.visto) return;
    enviando = true;
    revisar();
    try {
      const r = await fetch('/avisos/responder', { method: 'POST', credentials: 'same-origin', body: JSON.stringify({ id: p.id, que: que }) });
      if (!r.ok && r.status !== 409) throw new Error(r.status);
      lista.pendientes = lista.pendientes.filter(x => x.id !== p.id); // 409: ya se había contestado en la PC
      enviando = false;
      pintarPedido();
    } catch (x) {
      enviando = false;
      revisar();
      $('dondepedido').textContent = 'No se pudo enviar la respuesta. Probar otra vez, o contestar en la PC.';
    }
  }
  $('permitir').onclick = () => responder('permitido');
  $('rechazar').onclick = () => responder('rechazado');
  $('enlapc').onclick = () => responder('pc');

  // ---------- notificaciones de Windows ----------
  const CLAVE = n => n.id + '/' + n.app;
  let abiertas = new Map(), vistas = new Set(), quitar;
  // El contenido se pide a la PC recién cuando se toca.
  const contenido = n => fetch('/avisos/ver/' + n.id, { credentials: 'same-origin' })
    .then(r => r.ok ? r.json() : { titulo: '', texto: 'Ese aviso ya no está en la PC.' })
    .then(d => [d.titulo, d.texto].filter(Boolean).join('\n') || 'El aviso no tiene texto.')
    .catch(() => 'No se pudo leer. Probar otra vez.');
  function esconderTira(ms) { clearTimeout(quitar); quitar = setTimeout(() => { $('tira').hidden = true; }, ms); }
  function anunciar() {
    const nuevas = lista.notificaciones.filter(n => !vistas.has(CLAVE(n)) && n.hace < 60);
    vistas = new Set(lista.notificaciones.map(CLAVE));
    if (!nuevas.length || lista.pendientes.length) return; // un permiso pendiente ya está sonando
    const n = nuevas[0], t = $('tira'), [app, texto] = t.children;
    app.textContent = nuevas.length > 1 ? nuevas.length + ' avisos nuevos' : n.app;
    texto.textContent = nuevas.length > 1 ? 'Tocar para verlos' : 'Tocar para ver el contenido';
    t.onclick = async () => {
      if (nuevas.length > 1) { t.hidden = true; ir(1); return; }
      t.onclick = () => { t.hidden = true; };
      texto.textContent = await contenido(n);
      esconderTira(15000);
    };
    t.hidden = false;
    t.classList.remove('llega');
    void t.offsetWidth;
    t.classList.add('llega');
    sonar();
    esconderTira(8000);
  }

  const HACE = s => s < 60 ? 'recién' : s < 3600 ? 'hace ' + Math.floor(s / 60) + ' min' : s < 86400 ? 'hace ' + Math.floor(s / 3600) + ' h' : 'hace ' + Math.floor(s / 86400) + ' d';
  function fila(titulo, estado, clase, texto) {
    const li = document.createElement('li'), d = document.createElement('div'), t = document.createElement('strong'), r = document.createElement('span'), p = document.createElement('p');
    t.textContent = titulo;
    r.textContent = estado;
    r.className = clase;
    p.textContent = texto;
    d.append(t, r);
    li.append(d, p);
    return li;
  }
  function pintarLista() {
    const todo = lista.anteriores.map(a => ({ hace: a.hace, li: () => fila(a.titulo + (a.proyecto ? ', en ' + a.proyecto : ''), RESULTADO[a.resultado] + ', ' + HACE(a.hace), a.resultado, a.texto.replace(/\s+/g, ' ')) }))
      .concat(lista.notificaciones.map(n => ({ hace: n.hace, li: () => {
        const k = CLAVE(n), li = fila(n.app, HACE(n.hace), '', abiertas.get(k) || 'Tocar para ver el contenido'), p = li.lastChild;
        li.className = abiertas.has(k) ? 'aviso abierto' : 'aviso';
        li.tabIndex = 0;
        li.setAttribute('role', 'button');
        li.onclick = async () => {
          if (abiertas.delete(k)) { li.className = 'aviso'; p.textContent = 'Tocar para ver el contenido'; return; }
          abiertas.set(k, 'Leyendo…');
          p.textContent = 'Leyendo…';
          const t = await contenido(n);
          if (!abiertas.has(k)) return;
          abiertas.set(k, t);
          li.className = 'aviso abierto';
          p.textContent = t;
        };
        li.onkeydown = e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); li.click(); } };
        return li;
      } })));
    todo.sort((a, b) => a.hace - b.hace);
    const claves = new Set(lista.notificaciones.map(CLAVE));
    abiertas.forEach((v, k) => { if (!claves.has(k)) abiertas.delete(k); });
    $('listaavisos').hidden = !todo.length;
    $('sinavisos').hidden = !!todo.length;
    const donde = $('listaavisos').scrollTop;
    $('listaavisos').textContent = '';
    todo.forEach(x => $('listaavisos').append(x.li()));
    $('listaavisos').scrollTop = donde;
  }

  return {
    // Llega con los datos de la PC; solo se piden los avisos si cambió algo.
    cambio(v) {
      if (!v || v === version) return;
      version = v;
      fetch('/avisos', { credentials: 'same-origin' }).then(r => { if (!r.ok) throw new Error(r.status); return r.json(); }).then(d => {
        if (version !== v) return;
        const vistos = new Set(lista.pendientes.filter(p => p.visto).map(p => p.id));
        d.permisos.pendientes.forEach(p => { p.visto = vistos.has(p.id); });
        lista = { pendientes: d.permisos.pendientes, anteriores: d.permisos.anteriores, notificaciones: d.notificaciones };
        pintarPedido();
        anunciar();
        pintarLista();
      }).catch(() => { if (version === v) version = null; });
    },
    // Sin conexión no se puede contestar: el pedido sigue en la PC.
    cortar() { lista.pendientes = []; version = null; pintarPedido(); }
  };
})();
