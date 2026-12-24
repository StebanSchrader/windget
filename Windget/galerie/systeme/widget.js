// Arc de cercle au format SVG, en partant du haut.
const arc = (c, r, part) => {
  const a = Math.min(0.9999, Math.max(0.0001, part)) * 2 * Math.PI;
  return `M ${c},${c - r} A ${r},${r} 0 ${a > Math.PI ? 1 : 0} 1 ${c + r * Math.sin(a)},${c - r * Math.cos(a)}`;
};

const batteryColor = (level) => (level <= 20 ? "#ff5c5c" : "#4cc26b");
const loadColor = (level) => (level >= 90 ? "#ff5c5c" : "accent");

const ring = (w, item, size) => w.column({ align: "center", gap: 6 }, [
  w.stack({ width: size, height: size }, [
    w.canvas((c) => {
      const half = size / 2, r = half - 5;
      c.circle(half, half, r, { stroke: "#80808040", width: 7 });
      c.path(arc(half, r, item.level / 100), { stroke: item.color, width: 7 });
    }, { width: size, height: size }),
    w.column([w.spacer(), w.text(item.text ?? `${item.approximate ? "≈ " : ""}${Math.round(item.level)} %`, { size: size / (item.text ? 7 : 5), weight: "semibold", align: "center" }), w.spacer()]),
  ]),
  w.text(item.name, { size: 12, opacity: 0.8, align: "center", width: size + 14 }),
]);

export default (w) => {
  const s = w.system;
  w.refreshIn(2000);

  // Les batteries d'abord : sur un PC fixe, le processeur et la mémoire prennent la place libre.
  const items = [
    s.battery >= 0 && { kind: "batterie", name: s.charging ? "PC ⚡" : "PC", level: s.battery, color: batteryColor(s.battery) },
    ...s.devices.filter((d) => d.level >= 0).map((d) => ({ kind: "bluetooth", name: d.name, level: d.level, approximate: d.approximate, color: batteryColor(d.level) })),
    { kind: "processeur", name: "Processeur", level: s.cpu, color: loadColor(s.cpu) },
    { kind: "memoire", name: "Mémoire", level: s.memory, color: loadColor(s.memory) },
    // Connectés, mais leur batterie est inconnue.
    ...s.devices.filter((d) => d.level < 0).map((d) => ({ kind: "bluetooth", name: d.name, text: "Connecté", level: 0, color: "#00000000" })),
    w.settings.priorite === "bluetooth" && !s.devices.length && { kind: "bluetooth", name: "Bluetooth", text: "Aucun", level: 0, color: "#00000000" },
  ].filter(Boolean);
  // Ce que l'utilisateur a choisi au clic droit passe devant, le reste garde son ordre.
  const first = (item) => item.kind === w.settings.priorite;
  items.sort((a, b) => first(b) - first(a));

  const perRow = Math.floor(w.cols / 2), rows = Math.floor(w.rows / 2);
  const shown = items.slice(0, perRow * rows), lines = [];
  for (let i = 0; i < shown.length; i += perRow) lines.push(shown.slice(i, i + perRow));
  const size = Math.min(116, w.width / perRow - 34, w.height / lines.length - 58);

  return w.column({ padding: 14 }, [w.spacer(), ...lines.flatMap((line) => [
    w.row([w.spacer(), ...line.flatMap((item) => [ring(w, item, size), w.spacer()])]), w.spacer(),
  ])]);
};
