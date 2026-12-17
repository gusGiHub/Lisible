{
  const viewport = document.querySelector(".paper-scroll");
  const slider = document.querySelector("#pdf-zoom");
  const readout = document.querySelector("#zoom-value");
  let scale = 100;
  const zoom = (next, x = viewport.clientWidth / 2, y = viewport.clientHeight / 2) => {
    next = Math.min(250, Math.max(75, next));
    if (next === scale) return;
    const rect = viewport.getBoundingClientRect();
    const figures = [...viewport.querySelectorAll("figure")];
    const anchor = figures.find(figure => figure.getBoundingClientRect().bottom >= rect.top + y) || figures.at(-1);
    const sheet = anchor.querySelector(".sheet");
    const before = sheet.getBoundingClientRect();
    const px = (rect.left + x - before.left) / Math.max(1, before.width);
    const py = (rect.top + y - before.top) / Math.max(1, before.height);
    viewport.style.setProperty("--pdf-scale", next + "%");
    const after = sheet.getBoundingClientRect();
    viewport.scrollLeft += after.left + after.width * px - rect.left - x;
    viewport.scrollTop += after.top + after.height * py - rect.top - y;
    scale = next;
    slider.value = Math.round(scale);
    readout.textContent = Math.round(scale) + " %";
  };
  if (viewport && slider) {
    slider.addEventListener("input", () => zoom(Number(slider.value)));
    document.querySelector("#zoom-fit").addEventListener("click", () => zoom(100));
    viewport.addEventListener("wheel", event => {
      if (!event.ctrlKey) return;
      event.preventDefault();
      const bounds = viewport.getBoundingClientRect();
      const delta = event.deltaY * (event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? viewport.clientHeight : 1);
      zoom(scale * Math.exp(-delta * .0035), event.clientX - bounds.left, event.clientY - bounds.top);
    }, { passive: false });
    // Safari can emit separate gesture events instead of Ctrl+wheel.
    let pinchStart = 100;
    viewport.addEventListener("gesturestart", event => { event.preventDefault(); pinchStart = scale; }, { passive: false });
    viewport.addEventListener("gesturechange", event => {
      event.preventDefault(); zoom(pinchStart * event.scale);
    }, { passive: false });
  }
  const extracted = document.querySelector("#extracted");
  if (extracted) {
    const status = document.querySelector("#selection-status");
    const details = extracted.closest("details");
    const token = extracted.closest(".workbench").dataset.preview;
    const idle = status.textContent;
    let timer, controller, previous;
    const clear = () => document.querySelectorAll(".selection-mark").forEach(mark => mark.remove());
    const changed = () => {
      const start = extracted.selectionStart, end = extracted.selectionEnd;
      const key = details.open && end > start ? start + ":" + end : "";
      if (key === previous) return;
      previous = key;
      clearTimeout(timer);
      controller?.abort();
      clear();
      status.textContent = idle;
      if (!key) return;
      timer = setTimeout(async () => {
        const request = new AbortController();
        controller = request;
        try {
          const resp = await fetch("/selection", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ token, start, end }),
            signal: request.signal
          });
          if (request.signal.aborted) return;
          if (!resp.ok) {
            status.textContent = resp.status === 404 ? "Aperçu expiré. Analyse de nouveau le PDF." : "Repérage momentanément indisponible.";
            return;
          }
          const boxes = await resp.json();
          if (request.signal.aborted) return;
          let first;
          for (const box of boxes) {
            const sheet = document.querySelector("#pdf-page-" + box.page + " .sheet");
            if (!sheet) continue;
            const mark = document.createElement("span");
            mark.className = "selection-mark";
            mark.setAttribute("aria-hidden", "true");
            for (const [prop, value] of Object.entries({ left: box.x, top: box.y, width: box.width, height: box.height })) {
              mark.style[prop] = value + "%";
            }
            sheet.append(mark);
            first ??= mark;
          }
          if (first) {
            const bounds = first.getBoundingClientRect();
            const view = viewport.getBoundingClientRect();
            if (bounds.top < view.top || bounds.bottom > view.bottom) viewport.scrollTop += bounds.top - view.top - 35;
            if (bounds.left < view.left || bounds.right > view.right) viewport.scrollLeft += bounds.left - view.left - 20;
          }
          status.textContent = first ? "Sélection repérée sur le PDF." : "Position non retrouvée pour cette sélection.";
        } catch (error) {
          if (error.name !== "AbortError") status.textContent = "Repérage momentanément indisponible.";
        }
      }, 140);
    };
    extracted.addEventListener("select", changed);
    extracted.addEventListener("keyup", changed);
    extracted.addEventListener("pointerup", changed);
    document.addEventListener("selectionchange", () => { if (document.activeElement === extracted) changed(); });
    details.addEventListener("toggle", changed);
  }
}