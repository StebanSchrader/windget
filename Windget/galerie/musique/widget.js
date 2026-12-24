const white = "#fff", soft = "#ffffffb3";

const time = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, "0")}`;

const cover = (w, options) => w.media.cover
  ? w.image(w.media.cover, options)
  : w.stack({ ...options, background: "#ffffff1a" }, [w.column({ align: "center" }, [w.spacer(), w.icon("music", { size: 32, color: soft }), w.spacer()])]);

const play = (w, size) => w.button(w.icon(w.media.playing ? "pause" : "play", { size, color: white }), w.media.toggle,
  { label: w.media.playing ? "Pause" : "Lecture", radius: 99, padding: 10 });

const controls = (w, size) => w.row({ align: "center", gap: 4 }, [
  w.button(w.icon("previous", { size, color: white, opacity: w.media.canPrevious ? 1 : 0.35 }), w.media.previous, { label: "Précédent", radius: 99, disabled: !w.media.canPrevious }),
  play(w, size + 6),
  w.button(w.icon("next", { size, color: white, opacity: w.media.canNext ? 1 : 0.35 }), w.media.next, { label: "Suivant", radius: 99, disabled: !w.media.canNext }),
]);

const names = (w, size) => w.column({ gap: 2 }, [
  w.text(w.media.title || "Sans titre", { size, weight: "semibold", color: white }),
  w.text(w.media.artist, { size: size - 2, color: soft }),
]);

const progress = (w) => w.media.duration > 0 && w.column({ gap: 4 }, [
  w.progress(w.media.position, w.media.duration, { color: white }),
  w.row([w.text(time(w.media.position), { size: 11, color: soft }), w.spacer(), w.text(time(w.media.duration), { size: 11, color: soft })]),
]);

// Volume de l'application qui joue : une icône au survol du widget, qui s'ouvre en barre quand la souris passe dessus.
let volumeOpen = false;

const volume = (w, width) => {
  const m = w.media, level = m.volume, silent = m.muted || level === 0;
  if (level < 0) return false; // L'application n'a pas de son ouvert.
  return w.column({ align: "end", padding: 12 }, [
    w.row({ align: "center", height: 34, background: "#000000a6", radius: 17, onHover: (inside) => { volumeOpen = inside; }, ...(volumeOpen && { width: Math.min(width - 24, 220) }) }, [
      volumeOpen ? w.slider(m.muted ? 0 : level, 100, m.setVolume, { color: white, label: "Volume", margin: [14, 0, 2, 0], grow: 1 }) : w.spacer(),
      w.button(w.icon(silent ? "mute" : level < 50 ? "volumeLow" : "volume", { size: 16, color: white }), m.toggleMute,
        { label: m.muted ? "Rétablir le son" : "Couper le son", radius: 17, padding: 9 }),
    ]),
  ]);
};

export default (w) => {
  const m = w.media, hovered = w.hovered;
  if (!hovered) volumeOpen = false;
  if (!m.active) {
    return w.column({ align: "center", gap: 8, padding: 16 }, [
      w.spacer(), w.icon("music", { size: 28, opacity: 0.6 }), w.text("Rien en lecture", { opacity: 0.7 }), w.spacer(),
    ]);
  }

  const wide = w.cols >= 4, tall = w.rows >= 4;
  if (m.playing && (wide || tall)) w.refreshIn(1000);
  if (hovered) w.refreshIn(500); // Suit le mélangeur de Windows.

  // Petit : la pochette occupe tout le widget.
  if (!wide && !tall) {
    return w.stack({ background: m.color }, [
      cover(w, {}),
      w.column({ background: ["#00000000", "#00000033", "#000000d9"], padding: [12, 10] }, [
        w.spacer(),
        w.row({ align: "center" }, [{ ...names(w, 14), grow: 1 }, play(w, 16)]),
      ]),
      hovered && volume(w, w.width),
    ]);
  }

  // Moyen : pochette à gauche.
  if (!tall) {
    const side = w.height - 32, width = Math.min(side, w.width * 0.42);
    return w.row({ background: m.color, padding: 16, gap: 16 }, [
      w.stack({ width, height: side }, [cover(w, { radius: 8 }), hovered && volume(w, width)]),
      { ...w.column([names(w, 16), w.spacer(), progress(w), w.row([w.spacer(), controls(w, 16), w.spacer()])]), grow: 1 },
    ]);
  }

  // Grand : pochette en haut.
  return w.column({ background: m.color, padding: 16, gap: 12 }, [
    w.stack({ grow: 1 }, [cover(w, { radius: 8 }), hovered && volume(w, w.width - 32)]),
    names(w, wide ? 18 : 14), progress(w), w.row([w.spacer(), controls(w, wide ? 18 : 14), w.spacer()]),
  ]);
};
