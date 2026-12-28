'use strict';
// window.Tablet lo pone la app Android; en un navegador común no existe y el panel funciona igual, sin batería.
var tablet = window.Tablet || null;
var $ = function (id) { return document.getElementById(id); };

// ---------- escribir en pantalla solo lo que cambió ----------
var puesto = new Map();
function texto(el, v) { if (puesto.get(el) !== v) { puesto.set(el, v); el.textContent = v; } }

// ---------- acciones ----------
function accion(datos) {
  return fetch('/accion', { method: 'POST', credentials: 'same-origin', body: JSON.stringify(datos) })
    .then(function (r) { if (!r.ok) throw new Error(r.status); });
}

// ---------- hora y vidrio ----------
var corrimiento = 0; // la hora es la de la PC: el reloj de una tablet vieja se atrasa
var relojTimer;
function reloj() {
  var d = new Date(Date.now() + corrimiento);
  var h = d.getUTCHours(), m = d.getUTCMinutes();
  texto($('hora'), h + ':' + (m < 10 ? '0' : '') + m);
  texto($('fecha'), d.toLocaleDateString('es', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' }));
  clearTimeout(relojTimer);
  relojTimer = setTimeout(reloj, 60050 - d.getTime() % 60000);
}

// Cada panel muestra el pedazo de la imagen desenfocada que le toca: parece vidrio y no cuesta nada.
function pintar() {
  var w = innerWidth, h = innerHeight;
  document.querySelectorAll('.vidrio, .boton').forEach(function (el) {
    var x = 0, y = 0;
    for (var e = el; e; e = e.offsetParent) { x += e.offsetLeft + (e === el ? 1 : 0); y += e.offsetTop + (e === el ? 1 : 0); }
    el.style.backgroundSize = w + 'px ' + h + 'px';
    el.style.backgroundPosition = -x + 'px ' + -y + 'px';
  });
}
addEventListener('resize', pintar);

// ---------- medidas ----------
// Cada medida es una rama de ciruelo, como en Fuyu Glass: se llena, le brotan los capullos y lleva una flor en la punta.
document.querySelectorAll('.rama').forEach(function (r, i) {
  var brotes = [25, 50, 75].map(function (en, k) {
    var x = 102 * en / 100, s = k % 2 ? 1 : -1;
    return '<g class="brote"><path d="M' + x + ' ' + (10 + 2.5 * s) + 'l3 ' + 3.6 * s + '"/><circle cx="' + (x + 3.5) + '" cy="' + (10 + 7 * s) + '" r="1.7"/></g>';
  }).join('');
  var petalos = [0, 1, 2, 3, 4].map(function (k) {
    var a = (k * 72 - 90) * Math.PI / 180;
    return '<circle cx="' + (3.3 * Math.cos(a)).toFixed(1) + '" cy="' + (3.3 * Math.sin(a)).toFixed(1) + '" r="2.5"/>';
  }).join('');
  r.innerHTML = '<defs><linearGradient id="savia' + i + '"><stop class="hielo"/><stop class="ciruelo" offset="1"/></linearGradient></defs>'
    + '<rect class="tronco" y="8" width="102" height="4" rx="2"/>' + brotes
    + '<rect class="savia" y="8" width="102" height="4" rx="2" fill="url(#savia' + i + ')"/><g class="flor">' + petalos + '<circle class="centro" r="1.5"/></g>';
  crecer(r, 0);
});
function crecer(r, uso) {
  r.querySelector('.savia').setAttribute('width', (102 * uso / 100).toFixed(1));
  r.querySelector('.flor').setAttribute('transform', 'translate(' + Math.max(6, Math.min(96, 102 * uso / 100)).toFixed(1) + ' 10)');
  r.querySelectorAll('.brote').forEach(function (b, k) { b.classList.toggle('abierto', uso >= 25 * (k + 1)); });
}

function medida(id, uso, detalle, alerta) {
  var el = $(id);
  texto(el.querySelector('b'), uso == null ? '–' : String(uso));
  texto(el.querySelector('.temp'), detalle);
  var r = el.querySelector('.rama');
  if (puesto.get(r) !== uso) { puesto.set(r, uso); crecer(r, uso || 0); }
  if (el.classList.contains('alerta') !== alerta) el.classList.toggle('alerta', alerta);
}
var orden = '';
function acomodar(ids, hayGrafica) {
  if (!hayGrafica) ids = ids.filter(function (id) { return id !== 'gpu'; });
  if (orden === ids.join()) return;
  orden = ids.join();
  var caja = document.querySelector('.medidas');
  caja.hidden = !ids.length;
  ['cpu', 'gpu', 'ram', 'bat'].forEach(function (id) { $(id).hidden = ids.indexOf(id) < 0; });
  ids.forEach(function (id) { caja.appendChild($(id)); });
  pintar();
}
function coma(n) { return n.toFixed(1).replace('.', ','); }
function grados(t) { return t == null ? '' : t + ' °C'; }

// La app llama a esta función cuando cambia la batería.
window.bateria = function (b) {
  var como = b.temp >= 45 ? 'caliente, ' : b.carga ? 'cargando, ' : '';
  medida('bat', b.nivel, como + b.temp + ' °C', b.temp >= 45 || (b.nivel <= 15 && !b.carga));
};

// ---------- multimedia y volumen ----------
var volumen = 0, tocado = 0, enviando = false, pendiente = null;
function mostrarVolumen(v) {
  volumen = v;
  var ancho = $('volumen').clientWidth - 28;
  $('volumen').querySelector('.carril div').style.transform = 'scaleX(' + v + ')';
  $('volumen').querySelector('.perilla').style.transform = 'translateX(' + Math.round(v * ancho) + 'px)';
  $('volumen').setAttribute('aria-valuenow', Math.round(v * 100));
  texto($('nivel'), String(Math.round(v * 100)));
}
function mostrarMudo(m) {
  $('mudo').setAttribute('aria-pressed', m);
  document.querySelector('.sonido').classList.toggle('sin-voz', m);
}
// Un pedido por vez: mientras viaja uno, solo se guarda el último valor.
function enviarVolumen(v) {
  tocado = Date.now();
  if (enviando) { pendiente = v; return; }
  enviando = true;
  accion({ volumen: v }).catch(function () {}).then(function () {
    enviando = false;
    if (pendiente != null) { var p = pendiente; pendiente = null; enviarVolumen(p); }
  });
}
function arrastrar(e) {
  var r = $('volumen').getBoundingClientRect();
  var v = Math.max(0, Math.min(1, (e.clientX - r.left - 14) / (r.width - 28)));
  v = Math.round(v * 100) / 100;
  if (v === volumen) return;
  mostrarVolumen(v);
  if (v > 0) mostrarMudo(false);
  enviarVolumen(v);
}
$('volumen').addEventListener('pointerdown', function (e) { this.setPointerCapture(e.pointerId); arrastrar(e); });
$('volumen').addEventListener('pointermove', function (e) { if (this.hasPointerCapture(e.pointerId)) arrastrar(e); });
$('volumen').addEventListener('keydown', function (e) {
  var d = { ArrowRight: .05, ArrowUp: .05, ArrowLeft: -.05, ArrowDown: -.05 }[e.key];
  if (!d) return;
  e.preventDefault();
  mostrarVolumen(Math.round(Math.max(0, Math.min(1, volumen + d)) * 100) / 100);
  enviarVolumen(volumen);
});
$('mudo').addEventListener('click', function () {
  var m = this.getAttribute('aria-pressed') !== 'true';
  tocado = Date.now();
  mostrarMudo(m);
  accion({ silencio: m }).catch(function () { mostrarMudo(!m); });
});
document.querySelectorAll('[data-medio]').forEach(function (b) {
  b.addEventListener('click', function () {
    if (b.id === 'pausa') { tocado = Date.now(); b.classList.toggle('suena'); }
    accion({ medio: b.dataset.medio }).catch(function () {});
  });
});

// ---------- programas ----------
function crearBotones(lista) {
  var caja = $('botones');
  caja.textContent = '';
  caja.className = lista.length <= 4 ? 'dos' : lista.length > 12 ? 'cuatro' : '';
  if (!lista.length) {
    var p = document.createElement('p');
    p.className = 'vacio';
    p.textContent = 'Los accesos se agregan desde la PC, con el ícono de Botonera junto al reloj.';
    caja.appendChild(p);
  }
  lista.forEach(function (b) {
    var el = document.createElement('button'), img = new Image(), s = document.createElement('span');
    el.className = 'boton';
    img.alt = '';
    img.src = '/icono/' + b.id;
    s.textContent = b.nombre;
    el.append(img, s);
    var vuelta;
    function luego(clase, t, ms) {
      clearTimeout(vuelta);
      el.classList.remove('abriendo', 'fallo');
      el.classList.add(clase);
      s.textContent = t;
      vuelta = setTimeout(function () { el.classList.remove(clase); s.textContent = b.nombre; }, ms);
    }
    el.addEventListener('click', function () {
      if (el.classList.contains('abriendo')) return; // un toque doble no abre dos veces
      luego('abriendo', 'Abriendo', 1500);
      accion({ boton: b.id }).catch(function () { luego('fallo', 'No se pudo abrir', 4000); });
    });
    caja.appendChild(el);
  });
  pintar();
}

// ---------- personaje ----------
var personaje = '', personajes = [];
function mostrarPersonaje(n) {
  if (n === personaje) return;
  personaje = n;
  $('personaje').hidden = !n;
  if (n) $('personaje').querySelector('img').src = '/personajes/' + n;
  if (n && personajes.indexOf(n) < 0) // al empezar, o si se agregó una imagen desde la PC
    fetch('/personajes', { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (l) { personajes = l; }).catch(function () {});
}
$('personaje').addEventListener('click', function () {
  if (personajes.length < 2) return;
  tocado = Date.now();
  mostrarPersonaje(personajes[(personajes.indexOf(personaje) + 1) % personajes.length]);
  accion({ personaje: personaje }).catch(function () {});
});

// ---------- ajustes y energía ----------
$('ajustes').addEventListener('click', function () { accion({ sistema: 'ajustes' }).catch(function () {}); });
var PREGUNTA = $('pregunta').textContent, cuenta;
function menu(abierto) {
  clearInterval(cuenta);
  $('menu').hidden = !abierto;
  $('menu').classList.remove('contando');
  $('pregunta').textContent = PREGUNTA;
  (abierto ? $('cancelar') : $('energia')).focus({ preventScroll: true });
}
$('energia').addEventListener('click', function () { menu(true); });
$('cancelar').addEventListener('click', function () { menu(false); });
$('menu').addEventListener('click', function (e) { if (e.target === this) menu(false); });
addEventListener('keydown', function (e) { if (e.key === 'Escape' && !$('menu').hidden) menu(false); });
// Un toque sin querer no apaga nada: hay cinco segundos para arrepentirse.
document.querySelectorAll('[data-sistema]').forEach(function (b) {
  b.addEventListener('click', function () {
    var que = b.dataset.sistema, faltan = 5;
    var frase = { suspender: 'La PC se suspende en ', reiniciar: 'La PC se reinicia en ', apagar: 'La PC se apaga en ' }[que];
    clearInterval(cuenta);
    $('menu').classList.add('contando');
    $('pregunta').textContent = frase + faltan;
    cuenta = setInterval(function () {
      faltan--;
      if (faltan > 0) { $('pregunta').textContent = frase + faltan; return; }
      menu(false);
      accion({ sistema: que }).catch(function () {});
    }, 1000);
  });
});

// ---------- datos de la PC ----------
var version, interfaz;
function recibir(d) {
  var c = d.hora + d.zona * 60000 - Date.now();
  if (Math.abs(c - corrimiento) > 1500) { corrimiento = c; reloj(); }
  medida('cpu', d.cpu, d.ghz == null ? '' : coma(d.ghz) + ' GHz', false);
  acomodar(d.medidas, d.gpuNombre != null); // sin placa AMD no hay de dónde leerla
  if (!document.documentElement.classList.contains(d.tema)) document.documentElement.className = d.tema;
  texto($('gpu').querySelector('h2'), d.gpuNombre || 'Gráfica');
  medida('gpu', d.gpu, grados(d.gpuT), d.gpuT >= 90);
  medida('ram', d.ram, coma(d.ramGb) + ' GB', d.ram >= 92);
  if (Date.now() - tocado > 1200) { // no pelear con el dedo
    mostrarPersonaje(d.personaje);
    if (d.vol != null) { if (d.vol !== volumen || puesto.get($('nivel')) == null) mostrarVolumen(d.vol); mostrarMudo(d.mudo); }
    $('pausa').classList.toggle('suena', !!(d.medio && d.medio.suena));
  }
  texto($('titulo'), d.medio && d.medio.titulo || 'Nada sonando');
  texto($('autor'), d.medio && d.medio.autor || '');
  if (interfaz && interfaz !== d.ui) {
    // La app no deja que la página se recargue sola: al avisarle que se cortó, la vuelve a abrir entera.
    if (tablet) perdida(); else location.reload();
    return;
  }
  interfaz = d.ui;
  pantallaPc.modo(d.pantalla);
  avisos.cambio(d.avisos);
  if (version !== d.v) {
    var v = d.v;
    fetch('/botones', { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (l) { if (version === v) crearBotones(l); }).catch(function () { version = null; }); // si falla, se vuelve a pedir
    version = v;
  }
}

var flujo, vigia, reintento;
// Siempre se corta todo antes de seguir: así nunca queda más de una conexión ni más de un reintento.
function cortar() {
  if (flujo) { flujo.onmessage = flujo.onerror = null; flujo.close(); }
  flujo = null;
  clearTimeout(vigia);
  clearTimeout(reintento);
}
function perdida() {
  cortar();
  if (!$('menu').hidden) menu(false); // sin conexión no hay nada que apagar
  pantallaPc.cortar();
  avisos.cortar();
  if (tablet) tablet.perdida(); else reintento = setTimeout(conectar, 3000);
}
function conectar() {
  cortar();
  flujo = new EventSource('/eventos');
  vigia = setTimeout(perdida, 12000);
  flujo.onmessage = function (e) {
    clearTimeout(vigia);
    vigia = setTimeout(perdida, 12000); // sin datos por 12 s: la conexión murió aunque no avise
    recibir(JSON.parse(e.data));
  };
  flujo.onerror = perdida;
}

// Con la pantalla apagada no se recibe nada.
document.addEventListener('visibilitychange', function () {
  if (document.hidden) cortar();
  else if (!flujo) { reloj(); conectar(); }
});

// Mantener el dedo sobre la hora abre el menú de la tablet (ajustes, otras apps).
var apretado;
$('hora').addEventListener('pointerdown', function () { if (tablet) apretado = setTimeout(function () { tablet.menu(); }, 1500); });
['pointerup', 'pointercancel', 'pointerleave'].forEach(function (e) { $('hora').addEventListener(e, function () { clearTimeout(apretado); }); });

if (tablet) window.bateria(JSON.parse(tablet.bateria()));
else $('bat').querySelector('.temp').textContent = 'sin conexión';
conectar();
