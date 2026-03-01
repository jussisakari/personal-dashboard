'use strict';

const _base = window.API_BASE || '/api';
const _dateOverride = new URLSearchParams(window.location.search).get('date');
const WEATHER_URL    = `${_base}/weather`;
const DEPARTURES_URL = `${_base}/departures`;
const FLAGDAY_URL    = _dateOverride ? `${_base}/flagday?date=${encodeURIComponent(_dateOverride)}` : `${_base}/flagday`;
const CALENDAR_URL   = `${_base}/calendar`;
const REFRESH_SECONDS = 300;

let refreshTimer = null;
let countdown = REFRESH_SECONDS;

// --- Google token storage ---

function updateHeaderName(name) {
  const el = document.getElementById('header-title');
  if (el) el.textContent = name ? `HELLO, ${name.toUpperCase()}` : 'HELSINKI DASHBOARD';
}

function _loadStoredToken() {
  try {
    const stored = JSON.parse(localStorage.getItem('gauth_token') || 'null');
    if (stored && stored.expiresAt > Date.now()) {
      if (stored.name) updateHeaderName(stored.name);
      return stored.token;
    }
  } catch {}
  localStorage.removeItem('gauth_token');
  return null;
}

function saveToken(token, name) {
  // Tokens last 1 hour; store with 5-minute safety buffer
  localStorage.setItem('gauth_token', JSON.stringify({ token, expiresAt: Date.now() + 55 * 60 * 1000, name }));
}

function clearToken() {
  googleToken = null;
  localStorage.removeItem('gauth_token');
  updateHeaderName(null);
}

// Restore token immediately — available before the first fetchData() call
let googleToken = _loadStoredToken();

// --- Google Identity Services ---

function initGoogleAuth() {
  if (!window.GOOGLE_CLIENT_ID || !window.google?.accounts?.oauth2) return;
  window._tokenClient = google.accounts.oauth2.initTokenClient({
    client_id: window.GOOGLE_CLIENT_ID,
    scope: 'https://www.googleapis.com/auth/calendar.readonly profile',
    callback: async (resp) => {
      if (resp.error) {
        clearToken();
        fetchData();
        return;
      }
      const token = resp.access_token;
      googleToken = token;

      let name = null;
      try {
        const info = await fetch('https://www.googleapis.com/oauth2/v3/userinfo', {
          headers: { 'Authorization': `Bearer ${token}` }
        }).then(r => r.ok ? r.json() : null);
        name = info?.given_name || info?.name || null;
      } catch {}

      saveToken(token, name);
      updateHeaderName(name);
      fetchData();
    }
  });
}

// --- Formatters ---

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

function fmtCountdown(s) {
  return `${Math.floor(s / 60)}:${pad(s % 60)}`;
}

// --- Clock ---

function updateClock() {
  const now = new Date();
  const hki = new Date(now.toLocaleString('en-US', { timeZone: 'Europe/Helsinki' }));
  document.getElementById('clock').textContent =
    `${pad(hki.getHours())}:${pad(hki.getMinutes())}:${pad(hki.getSeconds())}`;
}

// --- Section builders ---

function buildWeatherBlock(w) {
  if (!w) return '<div class="line section-title">[WEATHER]&nbsp;<span class="error">unavailable</span></div>';
  if (w.error) return `<div class="line section-title">[WEATHER]&nbsp;<span class="error">${w.error}</span></div>`;

  const feelsLike = w.apparentTemperature != null && w.apparentTemperature !== w.temperature
    ? `&nbsp;<span class="dim">(feels ${fmtTemp(w.apparentTemperature)})</span>`
    : '';

  return `<div class="line section-title">[WEATHER]&nbsp;<span class="ok">${fmtTemp(w.temperature)}</span>${feelsLike}</div>`;
}

function buildDeparturesBlock(data) {
  if (!data) {
    return '<div class="line section-title">[BUS]</div><div class="line row error">> unavailable</div>';
  }

  const { departures, line: busLine } = data;
  const headsign = departures && departures.length > 0 ? departures[0].headsign : null;
  const headerText = headsign
    ? `BUS ${busLine} &#x2192; ${headsign}`
    : `BUS ${busLine}`;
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

function buildCalendarBlock(data) {
  const header = '<div class="line section-title">[CALENDAR]</div>';

  // Not signed in: show login button
  if (data === 'login') {
    const loginBtn = window.GOOGLE_CLIENT_ID
      ? `<div class="line row"><a href="#" class="accent" onclick="window._tokenClient && window._tokenClient.requestAccessToken(); return false;">[LOGIN WITH GOOGLE]</a></div>`
      : `<div class="line row dim">> (GOOGLE_CLIENT_ID not configured)</div>`;
    return ['<div class="separator"></div>', header, loginBtn].join('');
  }

  // Signed in but fetch failed
  if (!data) {
    return ['<div class="separator"></div>', header, '<div class="line row error">> unavailable</div>'].join('');
  }

  const { events } = data;
  if (!events || events.length === 0) {
    return ['<div class="separator"></div>', header, '<div class="line row dim">> no upcoming events</div>'].join('');
  }

  // Group events by daysFromNow
  const groups = new Map();
  for (const ev of events) {
    if (!groups.has(ev.daysFromNow)) groups.set(ev.daysFromNow, []);
    groups.get(ev.daysFromNow).push(ev);
  }

  function dayLabel(days) {
    if (days === 0) return 'Today';
    if (days === 1) return 'Tomorrow';
    return `In ${days} days`;
  }

  const parts = ['<div class="separator"></div>', header];
  for (const [days, dayEvents] of [...groups.entries()].sort((a, b) => a - b)) {
    parts.push(`<div class="line row dim">> ${dayLabel(days)}:</div>`);
    for (const ev of dayEvents) {
      const timeLabel = ev.isAllDay
        ? `<span class="dim">[all day]&nbsp;</span>`
        : `<span class="ok">${ev.startTime} - ${ev.endTime}&nbsp;</span>`;
      const titleClass = ev.isCancelled ? 'cancelled dim' : 'accent';
      const title = ev.htmlLink
        ? `<a href="${ev.htmlLink}" target="_blank" rel="noopener" class="${titleClass}" style="text-decoration:none;">${ev.title}</a>`
        : `<span class="${titleClass}">${ev.title}</span>`;
      parts.push(`<div class="line row" style="padding-left:4ch;">${timeLabel}${title}</div>`);
    }
  }

  return parts.join('');
}

// --- Render ---

function render(weather, departuresData, flagDay, calendarData) {
  let html = '';

  html += buildWeatherBlock(weather);

  html += '<div class="separator"></div>';
  html += buildDeparturesBlock(departuresData);

  html += buildFlagDayBlock(flagDay);
  html += buildCalendarBlock(calendarData);

  document.getElementById('content').innerHTML = html;
}

function updateStatus(msg, cssClass) {
  const el = document.getElementById('status');
  el.innerHTML = msg;
  el.className = cssClass || 'dim';
}

// --- Data fetching ---

async function fetchData() {
  updateStatus('<span class="cursor">█</span> Fetching...', 'dim');
  clearInterval(refreshTimer);

  const calendarFetch = googleToken
    ? fetch(CALENDAR_URL, {
        cache: 'no-store',
        headers: { 'Authorization': `Bearer ${googleToken}` }
      }).then(r => {
        if (r.status === 401) {
          clearToken();
          return Promise.reject(new Error('token-expired'));
        }
        return r.ok ? r.json() : Promise.reject(new Error(`HTTP ${r.status}`));
      })
    : Promise.reject(new Error('not-signed-in'));

  const [weatherResult, departuresResult, flagDayResult, calendarResult] = await Promise.allSettled([
    fetch(WEATHER_URL, { cache: 'no-store' }).then(r => r.ok ? r.json() : Promise.reject(new Error(`HTTP ${r.status}`))),
    fetch(DEPARTURES_URL, { cache: 'no-store' }).then(r => r.ok ? r.json() : Promise.reject(new Error(`HTTP ${r.status}`))),
    fetch(FLAGDAY_URL, { cache: 'no-store' }).then(r => r.ok ? r.json() : Promise.reject(new Error(`HTTP ${r.status}`))),
    calendarFetch
  ]);

  const allBaseFailed = [weatherResult, departuresResult, flagDayResult].every(r => r.status === 'rejected');
  if (allBaseFailed) {
    updateStatus(`<span class="error">> Error: connection failed &mdash; retrying in 30s</span>`, '');
    setTimeout(fetchData, 30000);
    return;
  }

  const weather        = weatherResult.status    === 'fulfilled' ? weatherResult.value    : { error: 'unavailable' };
  const departuresData = departuresResult.status === 'fulfilled' ? departuresResult.value : null;
  const flagDay        = flagDayResult.status    === 'fulfilled' ? flagDayResult.value    : null;

  let calendarData;
  if (calendarResult.status === 'fulfilled') {
    calendarData = calendarResult.value;
  } else if (calendarResult.reason?.message === 'not-signed-in' ||
             calendarResult.reason?.message === 'token-expired') {
    calendarData = 'login';
  } else {
    calendarData = null;  // signed in but fetch failed (server error)
  }

  render(weather, departuresData, flagDay, calendarData);
  countdown = REFRESH_SECONDS;
  startCountdown();
}

function startCountdown() {
  refreshTimer = setInterval(() => {
    countdown--;
    if (countdown <= 0) {
      clearInterval(refreshTimer);
      fetchData();
    } else {
      updateStatus(`<span class="dim">Refresh in ${fmtCountdown(countdown)} &mdash; <a href="#" onclick="fetchData();return false;" style="color:var(--amber);text-decoration:none;">[&#x21ba; now]</a></span>`, '');
    }
  }, 1000);
}

// Clock updates every second
setInterval(updateClock, 1000);
updateClock();

// Initial fetch
fetchData();
