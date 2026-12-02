---
layout: default
lang: en
title: "Templates"
description: "RobotWin Studio's ready-made circuit, robot and world templates: each cover is drawn in 3D from the template itself."
---

# Templates

The ready-made templates that **New project** opens on the start page. Each cover is drawn in 3D from the template itself: a circuit's board and parts, a robot's robot, a world's scene. The tag in the corner says its kind. In the app a click on a card makes a new project from that template.

<div class="tpl-grid">
{% for t in site.data.templates %}
  <figure class="tpl">
    <img src="{{ t.cover | relative_url }}" alt="{{ t.title_en }}" width="480" height="270" loading="lazy">
    <figcaption><span class="tpl-kind tpl-{{ t.kind_en | downcase }}">{{ t.kind_en }}</span> <strong>{{ t.title_en }}</strong><br><span>{{ t.text_en }}</span></figcaption>
  </figure>
{% endfor %}
</div>
