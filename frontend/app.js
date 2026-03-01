'use strict';

const _baseUrl = window.API_URL || '/api/dashboard';
const _dateOverride = new URLSearchParams(window.location.search).get('date');
const API_URL = _dateOverride ? `${_baseUrl}?date=${encodeURIComponent(_dateOverride)}` : _baseUrl;
const REFRESH_SECONDS = 60;

let refreshTimer = null;
let countdown = REFRESH_SECONDS;

// Wind direction degrees to compass abbreviation
function windDir(deg) {
  if (deg == null) return '?';
  const dirs = ['N','NE','E','SE','S','SW','W','NW'];
  return dirs[Math.round(deg / 45) % 8];
}

function pad(n) {
  return String(n).padStart(2, '0');
}

function fmtTemp(t) {
  if (t == null) return '?';
  return (t >= 0 ? '+' : '') + t.toFixed(1) + ' \u00b0C';
}

function fmtDelay(minutes) {
  if (minutes === 0) return '<span class="ok">on time</span>';
  if (minutes > 0) return `<span class="warn">+${minutes} min</span>`;
  return `<span class="ok">${minutes} min</span>`;
}

function updateClock() {
  const now = new Date();
  const hki = new Date(now.toLocaleString('en-US', { timeZone: 'Europe/Helsinki' }));
  document.getElementById('clock').textContent =
    `${pad(hki.getHours())}:${pad(hki.getMinutes())}:${pad(hki.getSeconds())}`;
}

function buildWeatherBlock(w) {
  if (!w) return '<div class="line row dim">> no data</div>';
  if (w.error) return `<div class="line row error">> ${w.error}</div>`;

  const obsTime = w.observedAt
    ? (() => {
        const d = new Date(w.observedAt);
        const hki = new Date(d.toLocaleString('en-US', { timeZone: 'Europe/Helsinki' }));
        return `${pad(hki.getHours())}:${pad(hki.getMinutes())}`;
      })()
    : '?';

  const feelsLike = w.apparentTemperature != null && w.apparentTemperature !== w.temperature
    ? `&nbsp;<span class="dim">(feels ${fmtTemp(w.apparentTemperature)})</span>`
    : '';

  return [
    `<div class="line row"><span class="label">> Temp:&nbsp;&nbsp;&nbsp;&nbsp;</span><span>${fmtTemp(w.temperature)}</span>${feelsLike}</div>`,
    `<div class="line row dim"><span class="label">> Observed:&nbsp;</span><span>${obsTime}</span></div>`,
  ].join('');
}

function buildDeparturesBlock(departures, busLine, stopId) {
  const stopDisplay = (stopId || '').replace('HSL:', 'H');
  const headsign = departures && departures.length > 0 ? departures[0].headsign : null;
  const headerText = headsign
    ? `BUS ${busLine || '?'} &#x2192; ${headsign}`
    : `BUS ${busLine || '?'} | ${stopDisplay}`;
  const header = `<div class="line section-title">[${headerText}]</div>`;

  if (!departures || departures.length === 0) {
    return header + '<div class="line row dim">> no departures</div>';
  }

  const rows = departures.map(d => {
    const badge = d.isRealtime
      ? `<span class="live-badge">[LIVE]</span>`
      : `<span class="sched-badge">[SCHED]</span>`;
    if (d.isCancelled) {
      return `<div class="line row"><span class="cancelled dep-time">> ${d.scheduledTime}</span><span class="error">CANCELLED</span><span>${badge}</span></div>`;
    }
    const scheduledNote = d.scheduledTime && d.scheduledTime !== d.departureTime
      ? `<span class="dim">&nbsp;(sched&nbsp;${d.scheduledTime})</span>`
      : '';
    return `<div class="line row"><span class="ok dep-time">> ${d.departureTime}</span><span>${fmtDelay(d.delayMinutes)}${scheduledNote}</span><span>${badge}</span></div>`;
  });

  return header + rows.join('');
}

function buildFlagDayBlock(flagDay) {
  if (!flagDay || !flagDay.isToday) return '';
  return [
    '<div class="separator"></div>',
    `<div class="line section-title">[FLAG DAY]</div>`,
    `<div class="line row accent">> ${flagDay.name}</div>`,
  ].join('');
}

function render(data) {
  const busLine = (window.BUS_LINE || '67');
  const stopId = (window.BUS_STOP_ID || 'HSL:2300');

  let html = '';

  // Weather
  html += `<div class="line section-title">[WEATHER]</div>`;
  html += buildWeatherBlock(data.weather);

  // Separator + Departures
  html += '<div class="separator"></div>';
  html += buildDeparturesBlock(data.departures, busLine, stopId);

  // Flag day (only when applicable)
  html += buildFlagDayBlock(data.flagDay);

  document.getElementById('content').innerHTML = html;
}

function updateStatus(msg, cssClass) {
  const el = document.getElementById('status');
  el.innerHTML = msg;
  el.className = cssClass || 'dim';
}

async function fetchData() {
  updateStatus('<span class="cursor">█</span> Fetching...', 'dim');
  clearInterval(refreshTimer);

  try {
    const res = await fetch(API_URL, { cache: 'no-store' });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    render(data);
    countdown = REFRESH_SECONDS;
    startCountdown();
  } catch (err) {
    updateStatus(`<span class="error">> Error: ${err.message}</span>`, '');
    // Retry after 30s on error
    setTimeout(fetchData, 30000);
  }
}

function startCountdown() {
  refreshTimer = setInterval(() => {
    countdown--;
    if (countdown <= 0) {
      clearInterval(refreshTimer);
      fetchData();
    } else {
      updateStatus(`<span class="dim">Refresh in ${countdown}s &mdash; <a href="#" onclick="fetchData();return false;" style="color:var(--amber);text-decoration:none;">[&#x21ba; now]</a></span>`, '');
    }
  }, 1000);
}

// Clock updates every second
setInterval(updateClock, 1000);
updateClock();

// Initial fetch
fetchData();
