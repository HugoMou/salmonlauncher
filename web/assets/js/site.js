/* SalmonLauncher website — interaction layer
   Copyright (C) 2026 Hugo Mou — GPL-3.0-or-later */
(function () {
  "use strict";

  var LANGS = ["en", "zh", "zh-hant", "ja"];
  /* Only an explicit choice is remembered; otherwise every load follows the system. */
  var LANG_KEY = "sl-lang-choice";
  var HTML_LANG = { en: "en", zh: "zh-CN", "zh-hant": "zh-Hant", ja: "ja" };
  var DICT = window.SL_I18N || {};
  var nodes = [];

  /* ---------- language ---------- */
  function collect() {
    nodes = [];
    document.querySelectorAll("[data-zh], [data-zh-html]").forEach(function (el) {
      var isHtml = el.hasAttribute("data-zh-html");
      nodes.push({
        el: el,
        kind: isHtml ? "html" : "text",
        en: isHtml ? el.innerHTML : el.textContent,
        zh: isHtml ? el.dataset.zhHtml : el.dataset.zh
      });
    });

    document.querySelectorAll("title[data-zh-title]").forEach(function (el) {
      nodes.push({
        el: el,
        kind: "title",
        en: el.textContent,
        zh: el.dataset.zhTitle
      });
    });

    document
      .querySelectorAll('meta[name="description"][data-zh-content]')
      .forEach(function (el) {
        nodes.push({
          el: el,
          kind: "meta",
          en: el.getAttribute("content") || "",
          zh: el.dataset.zhContent
        });
      });
  }

  function translate(node, lang) {
    if (lang === "en") return null;
    if (lang === "zh") return node.zh || null;

    var table = DICT[lang] || {};
    if (node.zh && table[node.zh] != null) return table[node.zh];

    /* fall back: Traditional Chinese to Simplified, Japanese to English */
    return lang === "zh-hant" ? node.zh || null : null;
  }

  function render(node, value, lang) {
    var next = value == null ? node.en : value;

    if (node.kind === "text") {
      node.el.textContent = next;
    } else if (node.kind === "html") {
      node.el.innerHTML = next;
    } else if (node.kind === "title") {
      node.el.textContent = next;
    } else {
      node.el.setAttribute("content", next);
    }
  }

  function applyLang(lang, remember) {
    if (LANGS.indexOf(lang) === -1) lang = "en";

    document.documentElement.dataset.lang = lang;
    document.documentElement.lang = HTML_LANG[lang];

    nodes.forEach(function (node) {
      render(node, translate(node, lang), lang);
    });

    document.querySelectorAll("[data-set-lang]").forEach(function (btn) {
      btn.setAttribute("aria-pressed", String(btn.dataset.setLang === lang));
    });

    if (remember) {
      try {
        localStorage.setItem(LANG_KEY, lang);
      } catch (e) {
        /* storage may be unavailable */
      }
    }
  }

  function detectLang() {
    var list = navigator.languages || [navigator.language || "en"];
    for (var i = 0; i < list.length; i++) {
      var tag = String(list[i]).toLowerCase();
      if (tag.indexOf("ja") === 0) return "ja";
      if (
        tag.indexOf("zh-hant") === 0 ||
        tag.indexOf("zh-tw") === 0 ||
        tag.indexOf("zh-hk") === 0 ||
        tag.indexOf("zh-mo") === 0
      ) {
        return "zh-hant";
      }
      if (tag.indexOf("zh") === 0) return "zh";
    }
    return "en";
  }

  function initLang() {
    collect();

    var saved = null;
    try {
      saved = localStorage.getItem(LANG_KEY);
    } catch (e) {
      saved = null;
    }

    applyLang(LANGS.indexOf(saved) !== -1 ? saved : detectLang());

    document.querySelectorAll("[data-set-lang]").forEach(function (btn) {
      btn.addEventListener("click", function () {
        applyLang(btn.dataset.setLang, true);
      });
    });
  }

  /* ---------- mobile menu ---------- */
  function initMenu() {
    var burger = document.querySelector(".burger");
    var menu = document.querySelector(".mobile-menu");
    if (!burger || !menu) return;
    burger.addEventListener("click", function () {
      var open = menu.classList.toggle("open");
      burger.setAttribute("aria-expanded", String(open));
    });
    menu.querySelectorAll("a").forEach(function (a) {
      a.addEventListener("click", function () {
        menu.classList.remove("open");
        burger.setAttribute("aria-expanded", "false");
      });
    });
  }

  /* ---------- reveal on scroll ---------- */
  function initReveal() {
    var items = document.querySelectorAll(".reveal");
    if (!items.length) return;

    if (!("IntersectionObserver" in window)) {
      items.forEach(function (el) {
        el.classList.add("in");
      });
      return;
    }

    var io = new IntersectionObserver(
      function (entries) {
        entries.forEach(function (entry) {
          if (entry.isIntersecting) {
            entry.target.classList.add("in");
            io.unobserve(entry.target);
          }
        });
      },
      { rootMargin: "0px 0px -12% 0px", threshold: 0.08 }
    );

    items.forEach(function (el) {
      io.observe(el);
    });
  }

  /* ---------- page chrome: progress + nav state ---------- */
  function initChrome() {
    var nav = document.querySelector(".nav");
    var bar = document.createElement("div");
    bar.className = "scroll-progress";
    bar.setAttribute("aria-hidden", "true");
    document.body.appendChild(bar);

    var ticking = false;
    function update() {
      ticking = false;
      var y = window.scrollY || window.pageYOffset;
      var max =
        document.documentElement.scrollHeight - window.innerHeight;
      var p = max > 0 ? y / max : 0;
      bar.style.transform = "scaleX(" + Math.min(1, Math.max(0, p)) + ")";
      bar.classList.toggle("on", y > 8);
      if (nav) nav.classList.toggle("scrolled", y > 8);
    }
    function onScroll() {
      if (ticking) return;
      ticking = true;
      window.requestAnimationFrame(update);
    }
    update();
    window.addEventListener("scroll", onScroll, { passive: true });
    window.addEventListener("resize", onScroll, { passive: true });
  }

  /* ---------- pointer spotlight ---------- */
  function initSpotlight() {
    var hoverable = window.matchMedia
      ? window.matchMedia("(hover: hover) and (pointer: fine)").matches
      : false;
    if (!hoverable) return;

    var els = document.querySelectorAll(
      ".card, .dl-card, .viz, .stat, .req, .legal, .mock"
    );
    els.forEach(function (el) {
      el.addEventListener(
        "pointermove",
        function (e) {
          var r = el.getBoundingClientRect();
          el.style.setProperty(
            "--mx",
            (((e.clientX - r.left) / r.width) * 100).toFixed(1) + "%"
          );
          el.style.setProperty(
            "--my",
            (((e.clientY - r.top) / r.height) * 100).toFixed(1) + "%"
          );
        },
        { passive: true }
      );
    });
  }

  /* ---------- hero mock tilt ---------- */
  function initTilt() {
    var stage = document.querySelector(".mock-stage");
    var mock = stage && stage.querySelector(".mock");
    if (!mock) return;
    if (!window.matchMedia("(hover: hover) and (pointer: fine)").matches) return;
    if (
      window.matchMedia &&
      window.matchMedia("(prefers-reduced-motion: reduce)").matches
    ) {
      return;
    }

    stage.addEventListener(
      "pointermove",
      function (e) {
        var r = stage.getBoundingClientRect();
        var x = (e.clientX - r.left) / r.width - 0.5;
        var y = (e.clientY - r.top) / r.height - 0.5;
        mock.style.setProperty("--ry", (x * 5).toFixed(2) + "deg");
        mock.style.setProperty("--rx", (-y * 4).toFixed(2) + "deg");
      },
      { passive: true }
    );
    stage.addEventListener("pointerleave", function () {
      mock.style.setProperty("--ry", "0deg");
      mock.style.setProperty("--rx", "0deg");
    });
  }

  /* ---------- hero parallax ---------- */
  function initHeroParallax() {
    var hero = document.querySelector(".hero");
    if (!hero) return;
    if (
      window.matchMedia &&
      window.matchMedia("(prefers-reduced-motion: reduce)").matches
    ) {
      return;
    }

    var ticking = false;
    function update() {
      ticking = false;
      var r = hero.getBoundingClientRect();
      if (r.bottom < 0 || r.top > window.innerHeight) return;
      var p = Math.min(1, Math.max(0, -r.top / r.height));
      hero.style.setProperty("--hero-py", (p * 34).toFixed(1) + "px");
    }
    function onScroll() {
      if (ticking) return;
      ticking = true;
      window.requestAnimationFrame(update);
    }
    update();
    window.addEventListener("scroll", onScroll, { passive: true });
    window.addEventListener("resize", onScroll, { passive: true });
  }

  /* ---------- ticker loop ---------- */
  function initTicker() {
    document.querySelectorAll(".ticker-track").forEach(function (track) {
      var set = track.querySelector(".ticker-set");
      if (!set || track.children.length > 1) return;
      var clone = set.cloneNode(true);
      clone.setAttribute("aria-hidden", "true");
      track.appendChild(clone);
      track.setAttribute("data-loop", "on");
    });
  }

  /* ---------- magnetic buttons ---------- */
  function initMagnetic() {
    if (!window.matchMedia) return;
    if (!window.matchMedia("(hover: hover) and (pointer: fine)").matches) return;
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;

    document.querySelectorAll(".btn-primary").forEach(function (btn) {
      btn.addEventListener(
        "pointermove",
        function (e) {
          var r = btn.getBoundingClientRect();
          var x = (e.clientX - r.left) / r.width - 0.5;
          var y = (e.clientY - r.top) / r.height - 0.5;
          btn.style.setProperty("--tx", (x * 4).toFixed(2) + "px");
          btn.style.setProperty("--ty", (y * 3).toFixed(2) + "px");
        },
        { passive: true }
      );
      btn.addEventListener("pointerleave", function () {
        btn.style.setProperty("--tx", "0px");
        btn.style.setProperty("--ty", "0px");
      });
    });
  }

  /* ---------- copy to clipboard ---------- */
  function copyText(text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      return navigator.clipboard.writeText(text);
    }
    return new Promise(function (resolve, reject) {
      var ta = document.createElement("textarea");
      ta.value = text;
      ta.style.position = "fixed";
      ta.style.opacity = "0";
      document.body.appendChild(ta);
      ta.select();
      try {
        document.execCommand("copy");
        resolve();
      } catch (e) {
        reject(e);
      } finally {
        document.body.removeChild(ta);
      }
    });
  }

  function initCopy() {
    document.querySelectorAll("[data-copy]").forEach(function (btn) {
      btn.addEventListener("click", function () {
        var id = btn.dataset.copy;
        var source = id
          ? document.getElementById(id)
          : btn.closest(".code") &&
            btn.closest(".code").querySelector("pre");
        if (!source) return;
        var text = source.textContent.trim();
        copyText(text).then(function () {
          var original = btn.textContent;
          btn.textContent = btn.dataset.copied || "COPIED";
          btn.classList.add("done");
          setTimeout(function () {
            btn.textContent = original;
            btn.classList.remove("done");
          }, 1600);
        });
      });
    });
  }

  /* ---------- small helpers ---------- */
  function initMisc() {
    document.querySelectorAll("[data-year]").forEach(function (el) {
      el.textContent = String(new Date().getFullYear());
    });
  }

  /* ---------- docs scrollspy ---------- */
  function initDocNav() {
    var links = document.querySelectorAll(".doc-nav a[href^='#']");
    if (!links.length || !("IntersectionObserver" in window)) return;
    var map = {};
    links.forEach(function (a) {
      map[a.getAttribute("href").slice(1)] = a;
    });
    var sections = document.querySelectorAll(".doc-body section[id]");
    var io = new IntersectionObserver(
      function (entries) {
        entries.forEach(function (entry) {
          if (!entry.isIntersecting) return;
          links.forEach(function (a) {
            a.classList.toggle("on", a.getAttribute("href") === "#" + entry.target.id);
          });
        });
      },
      { rootMargin: "-20% 0px -70% 0px" }
    );
    sections.forEach(function (s) {
      io.observe(s);
    });
  }

  function initStarToast() {
    if (document.getElementById("sl-toast")) return;
    var msgs = {
      en: "Download started. If this project helps you, a GitHub Star means a lot \u2014 thank you!",
      zh: "\u4e0b\u8f7d\u5df2\u5f00\u59cb\u3002\u5982\u679c\u8fd9\u4e2a\u9879\u76ee\u5bf9\u4f60\u6709\u7528\uff0c\u53bb GitHub \u70b9\u4e2a Star \u652f\u6301\u4e00\u4e0b\uff0c\u8c22\u8c22\uff01",
      "zh-hant": "\u4e0b\u8f09\u5df2\u958b\u59cb\u3002\u5982\u679c\u9019\u500b\u5c08\u6848\u5c0d\u4f60\u6709\u7528\uff0c\u53bb GitHub \u9ede\u500b Star \u652f\u6301\u4e00\u4e0b\uff0c\u8b1d\u8b1d\uff01",
      ja: "\u30c0\u30a6\u30f3\u30ed\u30fc\u30c9\u3092\u958b\u59cb\u3057\u307e\u3057\u305f\u3002\u3053\u306e\u30d7\u30ed\u30b8\u30a7\u30af\u30c8\u304c\u5f79\u306b\u7acb\u3063\u305f\u3089\u3001GitHub \u3067 Star \u3092\u3044\u305f\u3060\u3051\u308b\u3068\u52b1\u307f\u306b\u306a\u308a\u307e\u3059\uff01"
    };
    var btns = { en: "Star on GitHub", zh: "\u53bb\u70b9 Star", "zh-hant": "\u53bb\u9ede Star", ja: "Star \u3092\u3064\u3051\u308b" };
    var lang = document.documentElement.dataset.lang || "en";
    var toast = document.createElement("div");
    toast.id = "sl-toast";
    toast.className = "toast";
    toast.setAttribute("role", "status");
    var msg = document.createElement("span");
    msg.className = "toast-msg";
    msg.textContent = msgs[lang] || msgs.en;
    var btn = document.createElement("a");
    btn.className = "btn btn-primary btn-sm";
    btn.href = "https://github.com/HugoMou/salmonlauncher/stargazers";
    btn.target = "_blank";
    btn.rel = "noopener";
    btn.textContent = btns[lang] || btns.en;
    toast.appendChild(msg);
    toast.appendChild(btn);
    document.body.appendChild(toast);
    var hideTimer = null;
    function show() {
      toast.classList.add("on");
      if (hideTimer) window.clearTimeout(hideTimer);
      hideTimer = window.setTimeout(function () { toast.classList.remove("on"); }, 8000);
    }
    document.addEventListener("click", function (e) {
      var t = e.target;
      var a = t && t.closest ? t.closest('a[download], .rel-dl') : null;
      if (!a) return;
      if (a.classList.contains("gh")) return;
      show();
    });
  }

  function initSentBanner() {
    var sent = "";
    try { sent = new URLSearchParams(window.location.search).get("sent") || ""; } catch (err) { /* older browsers */ }
    if (!sent) return;
    var banner = document.getElementById("sent-banner");
    if (!banner) return;
    banner.hidden = false;
    if (banner.scrollIntoView) banner.scrollIntoView({ behavior: "smooth", block: "center" });
  }

  /* ---------- theme (dark default, light opt-in) ---------- */
  var THEME_META_DARK = "#0D1014";
  var THEME_META_LIGHT = "#FAFAF7";

  function syncThemeMeta() {
    var light = document.documentElement.dataset.theme === "light";
    var meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.setAttribute("content", light ? THEME_META_LIGHT : THEME_META_DARK);
  }

  function initTheme() {
    syncThemeMeta();
    var btn = document.querySelector(".theme-toggle");
    if (!btn) return;
    btn.addEventListener("click", function () {
      var toLight = document.documentElement.dataset.theme !== "light";
      if (toLight) {
        document.documentElement.dataset.theme = "light";
      } else {
        delete document.documentElement.dataset.theme;
      }
      try { localStorage.setItem("sl-theme", toLight ? "light" : "dark"); } catch (e) { /* private mode */ }
      syncThemeMeta();
    });
  }

  function boot() {
    initLang();
    initMenu();
    initTheme();
    initReveal();
    initChrome();
    initSpotlight();
    initTilt();
    initHeroParallax();
    initTicker();
    initMagnetic();
    initCopy();
    initMisc();
    initDocNav();
    initStarToast();
    initSentBanner();
    initInlineSubscribe();
  }

  // ---- inline subscribe band (index / download) ----
  var SUBM = {
    en: {
      sent: "Confirmation mail sent to {email} — click its link to finish subscribing.",
      already: "This address is already subscribed.",
      fail: "Subscription failed — please try again later.",
      busy: "Sending…"
    },
    "zh-CN": {
      sent: "确认邮件已发送到 {email}，请查收并点击确认链接完成订阅。",
      already: "该邮箱已订阅。",
      fail: "订阅失败，请稍后再试。",
      busy: "发送中…"
    },
    "zh-Hant": {
      sent: "確認郵件已發送到 {email}，請查收並點擊確認連結完成訂閱。",
      already: "該信箱已訂閱。",
      fail: "訂閱失敗，請稍後再試。",
      busy: "傳送中…"
    },
    ja: {
      sent: "{email} 宛に確認メールを送信しました。リンクをクリックして購読を完了してください。",
      already: "このメールアドレスは既に購読済みです。",
      fail: "購読に失敗しました。しばらくしてからもう一度お試しください。",
      busy: "送信中…"
    }
  };

  function siteLang() {
    var h = (document.documentElement.lang || "zh-CN").toLowerCase();
    if (h.indexOf("zh") === 0) return h.indexOf("hant") >= 0 || h.indexOf("tw") >= 0 || h.indexOf("hk") >= 0 ? "zh-Hant" : "zh-CN";
    if (h.indexOf("ja") === 0) return "ja";
    return "en";
  }

  function initInlineSubscribe() {
    document.querySelectorAll("form.sub-inline").forEach(function (f) {
      f.addEventListener("submit", function (e) {
        e.preventDefault();
        var st = f.querySelector(".sub-status");
        var btn = f.querySelector("button");
        var emailEl = f.querySelector('[name="email"]');
        var email = (emailEl && emailEl.value || "").trim();
        var L = SUBM[siteLang()] || SUBM["zh-CN"];
        if (!st || !btn || !emailEl) return;
        if (!email || email.indexOf("@") < 1) {
          st.hidden = false; st.className = "sub-status err"; st.textContent = L.fail;
          return;
        }
        btn.disabled = true; st.hidden = false; st.className = "sub-status"; st.textContent = L.busy;
        fetch("/api/subscribe.php", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ email: email, lang: siteLang(), website: f.website ? f.website.value : "" })
        }).then(function (r) { return r.json(); }).then(function (j) {
          var ok = !!(j && j.ok);
          st.textContent = ok ? (j.state === "already" ? L.already : L.sent.replace("{email}", email)) : L.fail;
          st.className = "sub-status " + (ok ? "ok" : "err");
          if (ok && j.state !== "already") emailEl.value = "";
        }).catch(function () {
          st.hidden = false; st.textContent = L.fail; st.className = "sub-status err";
        }).finally(function () { btn.disabled = false; });
      });
    });
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", boot);
  } else {
    boot();
  }
})();
