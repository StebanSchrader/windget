import { example } from "./exemple.js";

const white = "#fff", soft = "#ffffffb3";

// Codes météo internationaux (WMO) : [à partir de, nom, icône de jour, icône de nuit]
const codes = [
  [0, "Dégagé", "☀️", "🌙"], [1, "Peu nuageux", "🌤️", "🌙"], [2, "Nuageux", "⛅", "☁️"], [3, "Couvert", "☁️", "☁️"],
  [45, "Brouillard", "☁️", "☁️"], [51, "Bruine", "🌦️", "🌧️"], [61, "Pluie", "🌧️", "🌧️"], [71, "Neige", "🌨️", "🌨️"],
  [80, "Averses", "🌦️", "🌧️"], [85, "Averses de neige", "🌨️", "🌨️"], [95, "Orage", "⛈️", "⛈️"],
];
const weather = (code) => codes.findLast((c) => code >= c[0]) ?? codes[0];
const icon = (code, day) => weather(code)[day ? 2 : 3];
const degrees = (t) => `${Math.round(t)}°`;

const background = (code, day) => {
  if (!day) return ["#141b3c", "#2d3a68"];
  if (code >= 95) return ["#33384a", "#555b70"];
  if (code >= 45) return ["#46596e", "#66798d"];
  return code >= 3 ? ["#4a6580", "#6d879f"] : ["#1f66b8", "#4a8fd4"];
};

const days = ["dim.", "lun.", "mar.", "mer.", "jeu.", "ven.", "sam."];
const dayName = (date, i) => {
  const [y, m, d] = date.split("-").map(Number);
  return i === 0 ? "Auj." : days[new Date(Date.UTC(y, m - 1, d)).getUTCDay()];
};

const message = (w, text, button) => w.column({ align: "center", gap: 10, padding: 16 }, [
  w.spacer(), w.text("🌤️", { size: 30 }), w.text(text, { align: "center", lines: 3 }),
  button && w.button("Choisir une ville", w.openSettings, { background: "#ffffff1f", padding: [12, 6] }), w.spacer(),
]);

function load(w) {
  if (w.preview) return { name: "Paris", data: example };
  const city = w.settings.ville;
  if (!city) return { message: "Quelle est ta ville ?", button: true };

  const found = w.json(`https://geocoding-api.open-meteo.com/v1/search?count=1&language=fr&name=${encodeURIComponent(city)}`, { refresh: 86400 });
  if (!found.data) return { message: found.error ? "Pas de connexion" : "Chargement…" };
  const place = found.data.results?.[0];
  if (!place) return { message: `« ${city} » est introuvable`, button: true };

  const forecast = w.json(`https://api.open-meteo.com/v1/forecast?latitude=${place.latitude}&longitude=${place.longitude}`
    + "&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day"
    + "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=6", { refresh: 900 });
  if (!forecast.data) return { message: forecast.error ? "Pas de connexion" : "Chargement…" };
  return { name: place.name, data: forecast.data };
}

export default (w) => {
  const { name, data, message: text, button } = load(w);
  if (!data) return message(w, text, button);

  const now = data.current, today = data.daily, wide = w.cols >= 4, tall = w.rows >= 4;
  const range = `↑ ${degrees(today.temperature_2m_max[0])}  ↓ ${degrees(today.temperature_2m_min[0])}`;

  const header = w.row({ gap: 8 }, [
    { ...w.column([
      w.text(name, { size: 15, weight: "semibold", color: white }),
      w.text(degrees(now.temperature_2m), { size: 40, weight: "light", color: white }),
    ]), grow: 1 },
    wide && w.column({ align: "end" }, [
      w.text(icon(now.weather_code, now.is_day), { size: 24 }),
      w.text(weather(now.weather_code)[1], { size: 13, color: white }),
      w.text(range, { size: 12, color: soft }),
    ]),
  ]);

  const start = Math.max(0, data.hourly.time.findIndex((t) => t > now.time));
  const hours = () => w.row(Array.from({ length: w.cols + 1 }, (_, i) => start + i).filter((i) => i < data.hourly.time.length)
    .map((i) => ({ ...w.column({ align: "center", gap: 3 }, [
      w.text(`${Number(data.hourly.time[i].slice(11, 13))} h`, { size: 12, color: soft }),
      w.text(icon(data.hourly.weather_code[i], data.hourly.is_day[i]), { size: 17 }),
      w.text(degrees(data.hourly.temperature_2m[i]), { size: 13, weight: "semibold", color: white }),
    ]), grow: 1 })));

  const week = () => w.column({ gap: 6 }, today.time.slice(0, wide ? 5 : 4).map((date, i) => w.row({ align: "center", gap: 8 }, [
    w.text(dayName(date, i), { size: 13, color: white, width: 38 }),
    w.text(icon(today.weather_code[i], true), { size: 15 }),
    w.spacer(),
    w.text(degrees(today.temperature_2m_min[i]), { size: 13, color: soft }),
    w.text(degrees(today.temperature_2m_max[i]), { size: 13, weight: "semibold", color: white, width: 30, align: "end" }),
  ])));

  const summary = () => w.column({ gap: 2 }, [
    w.text(icon(now.weather_code, now.is_day), { size: 20 }),
    w.text(weather(now.weather_code)[1], { size: 13, color: white }), w.text(range, { size: 12, color: soft }),
  ]);

  return w.column({ background: background(now.weather_code, now.is_day), padding: 16, gap: 10 }, [
    header, w.spacer(), wide ? hours() : !tall && summary(), tall && week(),
  ]);
};
