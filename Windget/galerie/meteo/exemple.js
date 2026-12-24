// Données inventées, montrées dans la galerie pour ne contacter personne avant l'ajout du widget.
const hours = Array.from({ length: 24 }, (_, i) => i);
const code = [1, 1, 2, 2, 3, 61];

export const example = {
  current: { time: "2026-06-15T10:00", temperature_2m: 21, weather_code: 1, is_day: 1 },
  hourly: {
    time: hours.map((h) => `2026-06-15T${String(h).padStart(2, "0")}:00`),
    temperature_2m: hours.map((h) => 19 + 6 * Math.sin((h - 9) / 4)),
    weather_code: hours.map((h) => code[h % 6]),
    is_day: hours.map((h) => (h > 6 && h < 22 ? 1 : 0)),
  },
  daily: {
    time: [15, 16, 17, 18, 19, 20].map((d) => `2026-06-${d}`), weather_code: code,
    temperature_2m_max: [25, 26, 24, 22, 21, 19], temperature_2m_min: [14, 15, 15, 13, 12, 12],
  },
};
