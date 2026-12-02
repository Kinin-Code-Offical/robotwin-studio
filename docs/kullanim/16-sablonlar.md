---
layout: default
lang: tr
title: "Şablonlar"
description: "RobotWin Studio'nun hazır devre, robot ve dünya şablonları: her birinin kapağı şablonun kendisinden 3B çizilir."
---

# Şablonlar

Başlangıç sayfasında **Yeni proje** ile açılan hazır şablonlar. Her kapak şablonun kendisinden 3B çizilir: devrede kart ve parçaları, robotta robot, dünyada sahnesi. Köşedeki etiket türünü söyler. Uygulamada bir karta tıklamak o şablonla yeni bir proje kurar.

<div class="tpl-grid">
{% for t in site.data.templates %}
  <figure class="tpl">
    <img src="{{ t.cover | relative_url }}" alt="{{ t.title_tr }}" width="480" height="270" loading="lazy">
    <figcaption><span class="tpl-kind tpl-{{ t.kind_en | downcase }}">{{ t.kind_tr }}</span> <strong>{{ t.title_tr }}</strong><br><span>{{ t.text_tr }}</span></figcaption>
  </figure>
{% endfor %}
</div>
