(() => {
  "use strict";
  const one = (selector, root = document) => root.querySelector(selector);
  const all = (selector, root = document) => [...root.querySelectorAll(selector)];
  const demo = one(".demo");
  const modal = one("#modal");
  const lang = one("[data-lang]");
  const meshes = new Map();

  async function binary(url) {
    if (location.protocol !== "file:") {
      const response = await fetch(url);
      if (!response.ok) throw Error(response.statusText);
      return response.arrayBuffer();
    }
    const script = document.createElement("script");
    script.src = url + ".js";
    try {
      await new Promise((resolve, reject) => {
        script.onload = resolve;
        script.onerror = reject;
        document.head.append(script);
      });
      return Uint8Array.from(atob(script.dataset.mesh), c => c.charCodeAt(0)).buffer;
    } finally {
      script.remove();
    }
  }

  window.loadMesh = url => {
    if (!meshes.has(url)) meshes.set(url, binary(url));
    return meshes.get(url);
  };

  function showModel(project, slug) {
    const models = all("article", project);
    const chosen = models.find(item => item.dataset.model === slug) || models[0];
    for (const item of models) item.hidden = item !== chosen;
    return chosen;
  }

  function chooseView() {
    const hash = location.hash.slice(1);
    const [task, model] = hash.split("/");
    if (demo) {
      const choices = all("[data-show]");
      const tab = choices.find(a => a.dataset.show === task) || choices[0];
      if (!tab) return;
      for (const a of choices) a.setAttribute("aria-current", String(a === tab));
      for (const label of all("[data-part]")) label.hidden = label.dataset.part !== tab.dataset.show;
      for (const project of all(".project")) {
        project.hidden = project.dataset.task !== tab.dataset.show;
        if (!project.hidden && model) showModel(project, model);
      }
      for (const a of all('[data-nav="index"],[data-nav="tasks"]')) {
        a.setAttribute("aria-current", String(a.dataset.nav === (hash === "tasks" ? "tasks" : "index")));
      }
    } else if (one(".project")) {
      showModel(one(".project"), hash.replace(/^(model|report)-/, ""));
    }
    lang.hash = location.hash;
  }
  for (const project of all(".project")) showModel(project);
  chooseView();
  addEventListener("hashchange", chooseView);

  function remember(hash) {
    history.replaceState(null, "", "#" + hash);
    lang.hash = hash;
  }
  for (const tab of all("[data-show]")) tab.onclick = event => {
    event.preventDefault();
    const id = tab.dataset.show;
    const project = all(".project").find(item => item.dataset.task === id);
    remember(id + "/" + one("article:not([hidden])", project).dataset.model);
    chooseView();
  };
  for (const link of all("[data-pick]")) link.onclick = event => {
    event.preventDefault();
    link.closest("details").open = false;
    const project = link.closest(".project");
    const chosen = showModel(project, link.dataset.pick);
    remember((demo ? project.dataset.task + "/" : "model-") + link.dataset.pick);
    one("summary", chosen)?.focus({preventScroll: true});
  };
  for (const button of all("[data-side]")) button.onclick = () => {
    const bench = button.closest(".bench");
    one(".views", bench).dataset.view = button.dataset.side;
    for (const other of all("[data-side]", bench)) other.setAttribute("aria-pressed", String(other === button));
  };

  function closeMenus(except) {
    for (const menu of all("details[open]")) if (menu !== except) menu.open = false;
  }
  document.addEventListener("keydown", event => {
    if (event.key === "Escape") closeMenus();
  });

  function enlarge(element) {
    const focus = document.activeElement;
    const placeholder = document.createComment("");
    element.replaceWith(placeholder);
    modal.append(element);
    element.classList.add("full");
    modal.classList.toggle("reading", element.id === "method");
    document.documentElement.classList.add("locked");
    modal.onclose = () => {
      element.classList.remove("full");
      placeholder.replaceWith(element);
      document.documentElement.classList.remove("locked");
      focus?.focus({preventScroll: true});
    };
    modal.showModal();
    one('[data-action="close"]', modal)?.focus();
  }
  modal.addEventListener("click", event => {
    if (event.target === modal) modal.close();
  });

  for (const sheet of all(".sheet")) {
    let scale = 1, x = 0, y = 0, drag;
    const image = one("img", sheet);
    function move() {
      const dx = (scale - 1) * sheet.clientWidth / 2;
      const dy = (scale - 1) * sheet.clientHeight / 2;
      x = Math.max(-dx, Math.min(dx, x));
      y = Math.max(-dy, Math.min(dy, y));
      image.style.transform = "translate(" + x + "px," + y + "px) scale(" + scale + ")";
      sheet.classList.toggle("panning", scale > 1);
    }
    sheet.addEventListener("zoom", event => {
      const prev = scale;
      scale = event.detail === "reset" ? 1 :
        Math.max(1, Math.min(8, scale * (event.detail === "zoom-in" ? 1.5 : 1 / 1.5)));
      x *= scale / prev;
      y *= scale / prev;
      move();
    });
    sheet.addEventListener("pointerdown", event => {
      if (scale === 1) return;
      sheet.setPointerCapture(event.pointerId);
      drag = [event.clientX - x, event.clientY - y];
    });
    sheet.addEventListener("pointermove", event => {
      if (!drag) return;
      x = event.clientX - drag[0];
      y = event.clientY - drag[1];
      move();
    });
    sheet.addEventListener("lostpointercapture", () => { drag = null; });
    sheet.addEventListener("dragstart", event => event.preventDefault());
  }

  document.addEventListener("click", event => {
    closeMenus(event.target.closest("details"));
    if (event.target.closest('a[href="#method"]')) {
      event.preventDefault();
      enlarge(one("#method"));
      return;
    }
    const button = event.target.closest("[data-action]");
    if (!button) return;
    event.preventDefault();
    const action = button.dataset.action;
    const pane = button.closest(".pane");
    if (action === "close") {
      one(".sheet", modal)?.dispatchEvent(new CustomEvent("zoom", {detail:"reset"}));
      modal.close();
    } else if (action === "expand") {
      if (!modal.open) enlarge(pane);
      else if (button.matches(".sheet") && !button.matches(".panning")) {
        button.dispatchEvent(new CustomEvent("zoom", {detail:"zoom-in"}));
      }
    } else {
      one(".part", pane)?.dispatchEvent(new Event(action));
      one(".sheet", pane)?.dispatchEvent(new CustomEvent("zoom", {detail:action}));
    }
  });
  modal.addEventListener("close", () => {
    for (const sheet of all(".sheet.panning")) sheet.dispatchEvent(new CustomEvent("zoom", {detail:"reset"}));
  });

  const search = one(".search input");
  if (search) search.oninput = () => {
    const norm = value => value.toLowerCase().replaceAll("ё", "е");
    const words = norm(search.value.trim()).split(/\s+/);
    const cards = all(".card");
    for (const card of cards) card.hidden = !words.every(word => norm(card.textContent).includes(word));
    const count = cards.filter(card => !card.hidden).length;
    one(".empty").hidden = !!count;
    one(".count").textContent = count;
  };
  document.documentElement.classList.add("js");
})();
