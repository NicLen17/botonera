'use strict';
// La pantalla de la PC en la tablet. La PC decide si se puede ver o controlar.
window.pantallaPc = (function () {
  const $ = id => document.getElementById(id);
  const escena = $('escena'), lienzo = $('cuadro'), dibujo = lienzo.getContext('2d', { alpha: false });
  let ses = null;          // sesión abierta: { clave, controla, monitores }
  let cual = 0;            // monitor
  let z = 1, vx = 0, vy = 0; // zoom y esquina visible, en píxeles de la PC
  let foto = null;         // de qué parte de la PC es lo que está dibujado

  function pedir(ruta, cuerpo) {
    const h = ses ? { 'X-Sesion': ses.clave } : {};
    return fetch('/pantalla/' + ruta, cuerpo ? { method: 'POST', credentials: 'same-origin', headers: h, body: JSON.stringify(cuerpo) } : { credentials: 'same-origin', headers: h });
  }
  const esperar = ms => new Promise(s => setTimeout(s, ms));

  // ---------- abrir y cerrar ----------
  let abriendo = false, borra;
  function avisar(t) {
    clearTimeout(borra);
    $('avisopc').textContent = t;
    $('avisopc').hidden = !t;
    if (t) borra = setTimeout(() => avisar(''), Math.max(5000, t.length * 75));
  }
  let apagado = true;
  $('verpc').onclick = async () => {
    if (abriendo) return;
    if (apagado) { avisar('Ver la PC está apagado. Para activarlo, abrir Botonera en la PC y elegir "Ver y controlar" en "Usar la PC desde la tablet".'); return; }
    abriendo = true;
    avisar('Abriendo la pantalla de la PC');
    try {
      const r = await pedir('entrar', {}), d = await r.json();
      avisar(r.ok ? '' : d.error);
      if (r.ok) empezar({ clave: d.sesion, controla: d.controla, monitores: d.monitores });
    } catch (x) { avisar('No se pudo hablar con la PC. Probar otra vez.'); }
    abriendo = false;
  };
  function empezar(s) {
    ses = s;
    cual = 0;
    foto = null;
    cola = [];
    lienzo.width = lienzo.height = 1;
    $('pc').hidden = false;
    document.querySelector('main').style.display = 'none'; // tapado no hace falta dibujarlo
    $('otra').hidden = s.monitores.length < 2;
    $('escribir').hidden = !s.controla;
    teclas(false);
    decir(s.controla ? 'Tocar: clic. Mantener: clic derecho. Mantener y mover: arrastrar. Dos dedos: acercar.' : 'Solo ver. Dos dedos: acercar.', 6000);
    verTamanos(false);
    entera();
    bucle(s);
    tamanoElegido();
  }
  function terminar(texto) {
    if (!ses) return;
    ses = null;
    levantar();
    clearTimeout(deja);
    $('pc').hidden = true;
    document.querySelector('main').style.display = '';
    if (texto) avisar(texto);
  }
  $('cerrarpc').onclick = () => {
    const n = medida.n || 1;
    pedir('salir', { red: Math.round(medida.red / n), abrir: Math.round(medida.abrir / n), ritmo: medida.ritmo }).catch(() => {});
    terminar();
  };

  let deja, dicho = '';
  function decir(t, ms) {
    clearTimeout(deja);
    if (dicho !== t) { dicho = t; $('estadopc').textContent = t; }
    $('estadopc').hidden = !t;
    $('estadopc').className = ms ? '' : 'centro';
    if (ms) deja = setTimeout(() => decir(''), ms);
  }

  // ---------- imagen ----------
  // Dos pedidos en camino a la vez: mientras se abre una imagen ya viaja la siguiente. Se dibujan en el orden en que la PC las hizo.
  let medida;
  function bucle(s) {
    let serie = 1, ultima = 0, fallas = 0, tapada = false;
    const listas = new Map(), avisos = [];
    medida = { red: 0, abrir: 0, n: 0, ritmo: 0, en: 0, desde: 0 };
    const despertar = () => { avisos.splice(0).forEach(f => f()); };
    // Algo se perdió: la próxima imagen se pide entera.
    const deNuevo = vieja => { if (vieja !== serie) return; serie++; ultima = 0; listas.forEach(x => x.b.close()); listas.clear(); despertar(); };
    function avanzar() {
      for (let hay = true; hay;) {
        hay = false;
        listas.forEach((x, n) => {
          if (n <= ultima) { x.b.close(); listas.delete(n); } else if (!hay && (x.c.todo || n === ultima + 1)) {
            listas.delete(n);
            ultima = n;
            dibujar(x.c, x.b);
            const ya = performance.now();
            if (ya - medida.desde > 1000) { medida.desde = ya; medida.en = 0; }
            medida.ritmo = Math.max(medida.ritmo, ++medida.en);
            hay = true;
          }
        });
      }
      despertar();
    }
    async function pedidor() {
      while (s === ses) {
        if (document.hidden) { await esperar(500); continue; }
        const mia = serie;
        try {
          const r = await pedir('cuadro?serie=' + mia), t = performance.now();
          if (s !== ses) return;
          if (r.status === 410 || r.status === 401) { terminar((await r.json().catch(() => ({}))).error || 'Se cerró la vista.'); return; }
          const resta = +r.headers.get('X-Resta');
          if (r.status === 200) {
            const c = JSON.parse(r.headers.get('X-Cuadro')), cuerpo = await r.blob(), t2 = performance.now(), b = await createImageBitmap(cuerpo);
            if (s !== ses) { b.close(); return; }
            medida.red += t2 - t; medida.abrir += performance.now() - t2; medida.n++;
            if (mia !== serie) { b.close(); continue; }
            if (tapada) { tapada = false; decir(''); }
            listas.set(c.n, { c: c, b: b });
            avanzar();
            // Si la anterior todavía no llegó, la espera; si no llega, empieza de nuevo.
            const limite = Date.now() + 3000;
            while (s === ses && mia === serie && listas.has(c.n)) {
              if (Date.now() > limite) { deNuevo(mia); break; }
              await Promise.race([new Promise(f => avisos.push(f)), esperar(500)]);
            }
          } else if (r.status === 423) {
            decir((await r.json()).error);
            tapada = true;
            deNuevo(mia);
            await esperar(1000);
          } else if (r.status !== 204) throw new Error(r.status);
          else if (tapada) { tapada = false; decir(''); }
          if (resta <= 30 && !tapada) decir('Se cierra en ' + resta + ' s. Tocar la pantalla para seguir.', 1500);
          fallas = 0;
        } catch (x) {
          if (s !== ses) return;
          deNuevo(mia);
          if (++fallas > 12) { terminar('Se perdió la conexión con la PC.'); return; }
          await esperar(700);
        }
      }
    }
    pedidor();
    pedidor();
  }
  function dibujar(c, b) {
    if (lienzo.width !== c.ow || lienzo.height !== c.oh) { lienzo.width = c.ow; lienzo.height = c.oh; }
    dibujo.drawImage(b, c.px, c.py);
    b.close();
    foto = c;
    const m = ses.monitores[c.m];
    if (c.m === cual && (m.w !== c.mw || m.h !== c.mh)) { m.w = c.mw; m.h = c.mh; entera(); return; } // cambió la resolución
    ubicar();
  }
  // Lo ya dibujado acompaña al dedo mientras llega la imagen nueva.
  function ubicar() {
    const ve = foto && foto.m === cual;
    lienzo.style.visibility = ve ? '' : 'hidden';
    if (!ve) return;
    let k = foto.w * z / foto.ow;
    if (Math.abs(k - 1) < .003) k = 1;
    lienzo.style.transform = 'translate(' + Math.round((foto.x - vx) * z) + 'px,' + Math.round((foto.y - vy) * z) + 'px) scale(' + k + ')';
  }

  // ---------- zoom ----------
  const mon = () => ses.monitores[cual];
  const altoTotal = () => $('pc').clientHeight;
  const minimo = () => Math.min(escena.clientWidth / mon().w, altoTotal() / mon().h);
  function acomodar() {
    const m = mon(), w = escena.clientWidth / z, h = escena.clientHeight / z;
    vx = w >= m.w ? (m.w - w) / 2 : Math.round(Math.max(0, Math.min(m.w - w, vx)));
    vy = h >= m.h ? (m.h - h) / 2 : Math.round(Math.max(0, Math.min(m.h - h, vy)));
    ubicar();
    const cerca = z > minimo() * 1.04;
    $('acercar').querySelector('span').textContent = cerca ? 'Ver todo' : 'Acercar';
    $('acercar').setAttribute('aria-pressed', cerca);
    const x = Math.max(0, Math.floor(vx)), y = Math.max(0, Math.floor(vy)), sw = Math.min(m.w - x, Math.ceil(w)), sh = Math.min(m.h - y, Math.ceil(h));
    mandar(['v', cual, x, y, sw, sh, Math.max(16, Math.round(sw * z)), Math.max(16, Math.round(sh * z))]);
  }
  // Cambia el zoom dejando quieto el punto (px, py) de la pantalla.
  function acercar(nuevo, px, py) {
    nuevo = Math.max(minimo(), Math.min(2, nuevo));
    vx += px / z - px / nuevo;
    vy += py / z - py / nuevo;
    z = nuevo;
    acomodar();
  }
  function centrar(p) { vx = p.x - escena.clientWidth / z / 2; vy = p.y - escena.clientHeight / z / 2; acomodar(); }
  function entera() { z = minimo(); vx = vy = 0; ultimo = null; acomodar(); }
  $('acercar').onclick = () => {
    if (z > minimo() * 1.04) { const u = ultimo; entera(); ultimo = u; return; }
    z = Math.max(1, minimo() * 2);
    centrar(ultimo || { x: mon().w / 2, y: mon().h / 2 });
  };
  $('otra').onclick = () => {
    cual = (cual + 1) % ses.monitores.length;
    $('otra').querySelector('span').textContent = 'Monitor ' + (cual + 1);
    verTamanos(false);
    entera();
    tamanoElegido();
  };
  new ResizeObserver(() => { if (ses) { if (z < minimo()) z = minimo(); acomodar(); } }).observe(escena);

  // ---------- tamaño de textos e íconos: es la escala de Windows, solo mientras se mira ----------
  function verTamanos(si) {
    const m = mon(), l = m.escalas || [];
    $('tamano').hidden = !ses.controla || l.length < 2;
    $('tamano').setAttribute('aria-expanded', si);
    $('tamanos').hidden = !si;
    if (!si) return;
    $('tamanos').textContent = '';
    const p = document.createElement('p');
    p.textContent = 'Agranda textos e íconos de la PC. Al salir vuelve a como estaba.';
    $('tamanos').append(p);
    l.forEach(n => {
      const b = document.createElement('button');
      b.textContent = n + ' %';
      b.setAttribute('aria-pressed', n === m.escala);
      b.onclick = () => ponerTamano(n);
      $('tamanos').append(b);
    });
  }
  async function ponerTamano(n) {
    const s = ses, m = mon(), i = cual;
    verTamanos(false);
    if (n === m.escala && n === m.preferida) return;
    decir('Cambiando el tamaño', 4000);
    try {
      const r = await pedir('escala', { monitor: i, escala: n }), d = await r.json();
      if (s !== ses) return;
      if (r.ok) { m.escala = m.preferida = d.escala; decir(''); } else decir(d.error, 5000);
    } catch (x) { if (s === ses) decir('No se pudo cambiar el tamaño. Probar otra vez.', 5000); }
  }
  // La última elegida para ese monitor se pone sola.
  function tamanoElegido() { const m = mon(); if (ses.controla && m.preferida && m.preferida !== m.escala) ponerTamano(m.preferida); }
  $('tamano').onclick = () => verTamanos($('tamanos').hidden);

  // ---------- órdenes: una tanda por vez; de lo que se repite solo viaja lo último ----------
  let cola = [], viaja = false;
  function mandar(o) {
    const u = cola[cola.length - 1];
    if (o[0] === 'v') cola = cola.filter(x => x[0] !== 'v');
    else if (u && o[0] === 'm' && u[0] === 'm') cola.pop();
    else if (u && o[0] === 'w' && u[0] === 'w') { cola.pop(); o[3] += u[3]; o[4] += u[4]; }
    else if (u && o[0] === 't' && u[0] === 't' && u[1].length < 60) { cola.pop(); o[1] = u[1] + o[1]; }
    cola.push(o);
    if (!viaja) enviar();
  }
  async function enviar() {
    const s = ses;
    viaja = true;
    while (s && s === ses && cola.length) {
      const e = cola.splice(0, 60);
      // Si se corta, la tanda se pierde a propósito: repetir un clic sería peor que perderlo.
      await pedir('mando', { e: e }).catch(() => esperar(300));
    }
    viaja = false;
    if (ses && ses !== s && cola.length) enviar();
  }

  // ---------- dedos ----------
  const dedos = new Map();
  let gesto = '', desde, sostener, pellizco, ultimo = null, toqueAntes = { t: 0 }, avisado = 0, girado;
  const aPc = p => ({ x: Math.floor(vx + p.x / z), y: Math.floor(vy + p.y / z) });
  const dentro = p => p.x >= 0 && p.y >= 0 && p.x < mon().w && p.y < mon().h;
  const lugar = ev => { const r = escena.getBoundingClientRect(); return { x: ev.clientX - r.left, y: ev.clientY - r.top }; };
  function marcar(p, queda) {
    $('dedo').style.transform = 'translate(' + p.x + 'px,' + p.y + 'px)';
    $('dedo').classList.add('toca');
    if (!queda) requestAnimationFrame(() => requestAnimationFrame(() => $('dedo').classList.remove('toca')));
  }
  function levantar() {
    clearTimeout(sostener);
    $('dedo').classList.remove('toca');
    if (gesto === 'arrastre' && ses) mandar(['b', 0]);
    dedos.clear();
    gesto = '';
  }
  function medirPellizco() {
    const [a, b] = [...dedos.values()];
    return { d: Math.max(20, Math.hypot(a.x - b.x, a.y - b.y)), x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
  }
  escena.addEventListener('pointerdown', ev => {
    if (!ses || ev.target.closest('#tamanos')) return;
    ev.preventDefault();
    if (!$('tamanos').hidden) { verTamanos(false); return; }
    try { escena.setPointerCapture(ev.pointerId); } catch (x) { /* ya se levantó */ }
    const p = lugar(ev);
    dedos.set(ev.pointerId, p);
    if (Date.now() - avisado > 5000) { avisado = Date.now(); pedir('mando', { e: [] }).catch(() => {}); } // sigo acá
    if (dedos.size === 1) {
      desde = p;
      girado = p;
      gesto = 'quieto';
      if (ses.controla) sostener = setTimeout(() => { gesto = 'sostenido'; marcar(p, true); }, 450);
    } else if (dedos.size === 2) {
      clearTimeout(sostener);
      $('dedo').classList.remove('toca');
      if (gesto === 'arrastre') mandar(['b', 0]);
      gesto = 'dos';
      pellizco = medirPellizco();
    }
  });
  escena.addEventListener('pointermove', ev => {
    if (!ses || !dedos.has(ev.pointerId)) return;
    const p = lugar(ev);
    dedos.set(ev.pointerId, p);
    if (gesto === 'dos' && dedos.size === 2) {
      const n = medirPellizco();
      vx -= (n.x - pellizco.x) / z;
      vy -= (n.y - pellizco.y) / z;
      acercar(z * n.d / pellizco.d, n.x, n.y);
      pellizco = n;
      return;
    }
    if (gesto === 'quieto' && Math.hypot(p.x - desde.x, p.y - desde.y) > 12) {
      clearTimeout(sostener);
      gesto = ses.controla && dentro(aPc(desde)) ? 'rueda' : 'pasear';
    } else if (gesto === 'sostenido' && Math.hypot(p.x - desde.x, p.y - desde.y) > 12) {
      const a = aPc(desde);
      if (!dentro(a)) return;
      gesto = 'arrastre';
      mandar(['m', a.x, a.y]);
      mandar(['b', 1]);
    }
    if (gesto === 'rueda') {
      // Como en cualquier pantalla táctil: lo que está debajo sigue al dedo.
      const a = aPc(desde), dy = Math.round((p.y - girado.y) / z * 1.2), dx = Math.round((girado.x - p.x) / z * 1.2);
      if (dy || dx) { girado = p; mandar(['w', a.x, a.y, dy, dx]); }
    } else if (gesto === 'pasear') {
      vx -= (p.x - girado.x) / z;
      vy -= (p.y - girado.y) / z;
      girado = p;
      acomodar();
    } else if (gesto === 'arrastre') { ultimo = aPc(p); mandar(['m', ultimo.x, ultimo.y]); marcar(p, true); }
  });
  function soltar(ev) {
    if (!dedos.delete(ev.pointerId)) return;
    clearTimeout(sostener);
    const hecho = gesto;
    if (gesto !== 'dos' || !dedos.size) gesto = '';
    $('dedo').classList.remove('toca');
    if (!ses) return;
    if (hecho === 'arrastre') { mandar(['b', 0]); return; }
    if (ev.type !== 'pointerup' || hecho !== 'quieto' && hecho !== 'sostenido') return;
    let a = aPc(desde);
    if (!dentro(a)) return;
    ultimo = a;
    if (!ses.controla) return;
    // El segundo toque de un doble clic cae exactamente donde el primero; si no, Windows no lo cuenta.
    const ya = Date.now();
    if (hecho === 'quieto' && ya - toqueAntes.t < 450 && Math.hypot(desde.x - toqueAntes.x, desde.y - toqueAntes.y) < 30) a = toqueAntes.a;
    toqueAntes = { t: ya, x: desde.x, y: desde.y, a: a };
    marcar(desde);
    mandar(['c', a.x, a.y, hecho === 'sostenido' ? 1 : 0]);
  }
  escena.addEventListener('pointerup', soltar);
  escena.addEventListener('pointercancel', soltar);
  escena.addEventListener('contextmenu', ev => ev.preventDefault());

  // ---------- teclado ----------
  // Propio: el de Android taparía casi toda la imagen y no tiene Ctrl, Alt, Win ni flechas.
  const LETRAS = [
    ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0', 'borrar'],
    ['q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o', 'p', '´'],
    ['a', 's', 'd', 'f', 'g', 'h', 'j', 'k', 'l', 'ñ', 'enter'],
    ['shift', 'z', 'x', 'c', 'v', 'b', 'n', 'm', ',', '.', '-'],
    ['simbolos', 'ctrl', 'alt', 'win', 'espacio', 'izq', 'abajo', 'arriba', 'der']];
  const SIMBOLOS = [
    ['!', '"', '#', '$', '%', '&', '/', '(', ')', '=', 'borrar'],
    ['?', '¿', '¡', '@', '*', '+', '_', ':', ';', "'", 'supr'],
    ['<', '>', '[', ']', '{', '}', '\\', '|', '~', '^', 'enter'],
    ['esc', 'tab', 'inicio', 'fin', 'repag', 'avpag', 'ü', 'ç', '€', '°', '`'],
    LETRAS[4]];
  const NOMBRE = { borrar: 'Borrar', enter: 'Enter', shift: 'Mayús', simbolos: '?#+', ctrl: 'Ctrl', alt: 'Alt', win: 'Win', espacio: 'Espacio', izq: '←', abajo: '↓', arriba: '↑', der: '→', supr: 'Supr', esc: 'Esc', tab: 'Tab', inicio: 'Inicio', fin: 'Fin', repag: 'RePág', avpag: 'AvPág' };
  const ANCHO = { borrar: 'x15', enter: 'x15', espacio: 'x5' };
  const HABLADO = { shift: 'Mayúsculas', simbolos: 'Símbolos', izq: 'Izquierda', abajo: 'Abajo', arriba: 'Arriba', der: 'Derecha' };
  let hoja = LETRAS, puestos = new Set(), repite;
  function pintarTeclas() {
    const caja = $('teclado'), mayus = puestos.has('shift');
    caja.textContent = '';
    hoja.forEach(fila => {
      const f = document.createElement('div');
      fila.forEach(t => {
        const b = document.createElement('button');
        b.dataset.t = t;
        b.textContent = t === 'simbolos' && hoja === SIMBOLOS ? 'abc' : NOMBRE[t] || (mayus && t !== '´' ? t.toUpperCase() : t);
        b.className = (NOMBRE[t] ? 'fina ' : '') + (ANCHO[t] || '');
        if (HABLADO[t]) b.setAttribute('aria-label', HABLADO[t]);
        f.append(b);
      });
      caja.append(f);
    });
    marcarPuestos();
  }
  function marcarPuestos() {
    $('teclado').querySelectorAll('button').forEach(b => {
      if (['shift', 'ctrl', 'alt', 'win', '´'].includes(b.dataset.t)) b.setAttribute('aria-pressed', puestos.has(b.dataset.t));
      if (b.dataset.t.length === 1) b.textContent = puestos.has('shift') ? b.dataset.t.toUpperCase() : b.dataset.t;
    });
  }
  function pulsar(t) {
    if (t === 'simbolos') { hoja = hoja === LETRAS ? SIMBOLOS : LETRAS; pintarTeclas(); return; }
    if (['shift', 'ctrl', 'alt', 'win', '´'].includes(t)) {
      if (!puestos.delete(t)) puestos.add(t);
      else if (t === 'win' && !puestos.size) mandar(['k', 'win', []]); // dos veces Win: abrir Inicio
      marcarPuestos();
      return;
    }
    const con = ['ctrl', 'alt', 'win', 'shift'].filter(m => puestos.has(m));
    if (t.length > 1 || con.some(m => m !== 'shift')) mandar(['k', t, con]);
    else {
      let c = t;
      if (puestos.has('´')) c = { a: 'á', e: 'é', i: 'í', o: 'ó', u: 'ú' }[t] || '´' + t;
      mandar(['t', puestos.has('shift') ? c.toUpperCase() : c]);
    }
    if (puestos.size) { puestos.clear(); marcarPuestos(); }
  }
  $('teclado').addEventListener('pointerdown', ev => {
    const b = ev.target.closest('button');
    if (!b || !ses) return;
    ev.preventDefault();
    const t = b.dataset.t;
    pulsar(t);
    clearInterval(repite);
    if (['borrar', 'supr', 'izq', 'der', 'arriba', 'abajo'].includes(t)) {
      const ya = Date.now();
      repite = setInterval(() => { if (Date.now() - ya > 450) pulsar(t); }, 90);
    }
  });
  ['pointerup', 'pointercancel', 'pointerleave'].forEach(e => $('teclado').addEventListener(e, () => clearInterval(repite)));
  function teclas(si) {
    clearInterval(repite);
    puestos.clear();
    hoja = LETRAS;
    $('teclado').hidden = !si;
    $('escribir').setAttribute('aria-pressed', si);
    if (si) {
      pintarTeclas();
      if (ultimo) { // que el teclado no tape donde se acaba de tocar
        const y = (ultimo.y - vy) * z;
        if (y > escena.clientHeight - 30) { vy = ultimo.y - escena.clientHeight / z / 2; acomodar(); }
      }
    }
  }
  $('escribir').onclick = () => teclas($('teclado').hidden);

  return {
    // La PC avisa si está permitido; si no, el botón explica cómo activarlo.
    modo(m) { apagado = !m || m === 'no'; },
    cortar() { terminar(); }
  };
})();
