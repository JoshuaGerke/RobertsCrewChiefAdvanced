# -*- coding: utf-8 -*-
"""Aktualisiert die bebilderten Anleitungen (DE/EN/ES) auf den aktuellen Versionsstand.

Die Seiten mit Bildschirmbildern bleiben erhalten. Neu erzeugt werden das Deckblatt
"Bitte zuerst lesen", die Crew-Seite und die Seite mit den Neuerungen; auf allen übrigen
Seiten wird die Fußzeile mit Version und Stand ersetzt.

Aufruf (Python 3 mit reportlab und pypdf, Schrift DejaVu Sans):
    python docs/anleitung/aktualisieren.py
Optional: --fonts <Ordner mit DejaVuSans.ttf und DejaVuSans-Bold.ttf>
"""
import argparse
import io
import os
import sys

from pypdf import PdfReader, PdfWriter
from reportlab.lib.colors import Color
from reportlab.lib.styles import ParagraphStyle
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas
from reportlab.platypus import Frame, Paragraph, Spacer, KeepInFrame

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
LOGO = os.path.join(ROOT, "CrewChiefV4", "AiTeam", "ui", "logo.jpg")

VERSION = "0.53"

W, H = 841.8898, 595.2756
DARK = Color(0.0902, 0.1294, 0.1412)
COVER = Color(0.065, 0.09, 0.1)
LIME = Color(0.7647, 0.9490, 0.2157)
BADGE = Color(0.5529, 0.7216, 0.1216)
SOFT = Color(0.9294, 0.9569, 0.8745)
MUTED = Color(0.322, 0.38, 0.4)
WHITE = Color(1, 1, 1)

TEXT = {
    "de": {
        "file": "ANLEITUNG_RRCA_DE.pdf",
        "footer": "RRCA Alpha {v} | Kostenlose Testversion | Stand: 10. Dezember 2026",
        "cover_footer": "RRCA Alpha {v} | 10.12.2026",
        "cover_title": "Bitte zuerst lesen",
        "cover_sub": "Kostenlose Testversion Alpha {v} | Stand: 10. Dezember 2026",
        "cover": [
            ("Diese Anleitung",
             "Die folgenden 16 Seiten zeigen Schritt für Schritt Einrichtung und Bedienung. Seite 2 fasst zusammen, was seit Alpha 0.32 "
             "dazugekommen ist. Die Seiten 3 und 4 zeigen Funksprache, Funkbefehle und den Spotter, Seite 13 die Funkberichte. Die "
             "Bildschirmbilder stammen aus den Versionen vom 7. und 24. November 2026; die gezeigten Menüs und Abläufe gelten weiter. "
             "Alle Neuerungen Version für Version stehen in README_DE.md."),
            ("Download und Installation",
             "Download: github.com/JoshuaGerke/RobertsCrewChiefAdvanced unter „Releases“. Die ZIP komplett in einen neuen Ordner "
             "entpacken, zum Beispiel C:\\Simracing\\RRCA, und dort CrewChiefV4.exe starten. RRCA nutzt eigene Ordner für Profile und "
             "Sounds, dein normaler Crew Chief bleibt unberührt. Nicht beide gleichzeitig für dieselbe Sim betreiben und kein "
             "Crew-Chief-Update über den RRCA-Ordner installieren. Neue offizielle Versionen meldet RRCA beim Start; nach deiner "
             "Bestätigung aktualisiert es sich selbst."),
            ("Sprachbefehle von Crew Chief und Funkbefehle der Crew",
             "RRCA liefert Microsofts Microsoft.Speech.dll nicht mit. Die klassischen, englischen Sprachbefehle von Crew Chief nutzen "
             "deshalb die Spracherkennung von Windows. Dafür in Windows unter Einstellungen → Zeit und Sprache → Sprache und Region "
             "Englisch mit Spracherkennung installieren. Ben, Mik und Sara brauchen das nicht: Sie hören über ihre eigene Funktaste und "
             "die Cloud-Spracherkennung zu. „Spotter aus“ und „Spotter ein“ schalten nur Saras Seitenansagen links, rechts und frei und "
             "funktionieren in Deutsch, Englisch und Spanisch (Seite 3)."),
            ("Eigene Funksätze",
             "Neben der EXE liegen die festen Funksätze je Funksprache: Rennfunk.de.json, Rennfunk.en.json und Rennfunk.es.json. Du "
             "kannst sie bei geschlossenem RRCA anpassen. Ist eine Datei fehlerhaft, gelten die eingebauten Sätze. Ein Update "
             "überschreibt die Dateien, deshalb eigene Änderungen vorher sichern."),
            ("Kosten, Schlüssel und Fehlerberichte",
             "RRCA ist kostenlos. Für KI und Stimmen brauchst du eigene Konten bei OpenRouter und ElevenLabs; deren Nutzung kann Geld "
             "kosten. Deine Schlüssel werden verschlüsselt in deinem Windows-Profil gespeichert und nie mit dem Paket weitergegeben. "
             "Fehler bitte mit Version (VERSION.txt im Paket), Sim, Strecke, Uhrzeit und gehörter Meldung im RRCA-Thread auf "
             "forum.virtualracing.org melden."),
        ],
        "crew_title": "Deine KI-Crew für Crew Chief",
        "crew_sub": "Was sie ist, was du brauchst und wie du vom Entpacken zum ersten Funkspruch kommst.",
        "crew_intro": "RRCA erweitert Crew Chief um Ben, Mik und Sara. Die Crew wertet verfügbare Simulationsdaten aus, priorisiert "
                      "bestätigte Ereignisse und verbindet lokale Ansagen mit KI-Gesprächen und gewählten, natürlich klingenden Stimmen.",
        "crew_box_title": "Crew Chief bleibt die Grundlage",
        "crew_box": "Das klassische Crew-Chief-Fenster und RRCA gehören zu derselben erweiterten Anwendung. Das alte Fenster kann "
                    "minimiert im Hintergrund bleiben. Ein zweiter Crew Chief muss nicht parallel gestartet werden.",
        "roles_title": "Die drei Rollen",
        "roles": ["<b>Ben:</b> Rennbeobachtung und Strategie, Vorder- und Hintermann, Antworten auf allgemeine Fragen.",
                  "<b>Mik:</b> Auto, Reifen, Sprit, Schäden und Technik.",
                  "<b>Sara:</b> Spotterin für links, rechts und frei, dazu Gelb, Unfälle, Dreher, stehende und langsame Autos bis "
                  "200 m voraus, Safety Car sowie Boxenstopps und Ausfälle im ganzen Feld."],
        "test_title": "Wichtig vor dem ersten Test",
        "test": "Alpha-Software kann falsche, verspätete oder fehlende Ansagen liefern. Geprüft wird laufend mit echten Rennen in "
                "iRacing, Automobilista 2, RaceRoom und Le Mans Ultimate; andere Sims sind weniger getestet. Funk und Sara sprechen "
                "Deutsch, Englisch oder Spanisch (KI &amp; Funk → Funksprache); die Oberfläche ist DE/EN/ES wählbar.",
        "crew_note": "Kostenloses, nichtkommerzielles Privatprojekt auf Basis von Crew Chief V4 (Britton IT Ltd, MIT). Danke an die "
                     "Entwickler. Eine zusätzliche persönliche Entwicklerfreigabe ist bisher nicht belegt. Externe KI- und "
                     "Stimmenanbieter können Geld kosten.",
        "new_title": "Neu seit Alpha 0.32: Nur Belegtes, viel Abwechslung",
        "new_sub": "Was bis Alpha {v} dazugekommen ist. Gilt in allen Sims gleich, wo nicht anders genannt.",
        "new": [
            ("Sara warnt nur vor Belegtem:", "Dreher, stehende und echt langsame Autos bis 200 m voraus, nie in der Boxengasse. "
             "Bremsen vor einer Kurve ist keine Gefahr. Gelb nennt den Fahrer, der selbst die Gefahr ist."),
            ("Spotter aus heißt nur Spotter aus:", "Links, rechts und frei schweigen. Verkehr, Gefahren, Gelb und Safety Car kommen "
             "weiter."),
            ("Viel mehr Abwechslung:", "Jede Ansage hat 6 bis 8 Fassungen in Deutsch, Englisch und Spanisch. Die Crew meidet die "
             "zuletzt gehörten."),
            ("Bestzeiten im ganzen Feld:", "mit Namen und Abstand zu deiner Bestzeit, Topspeed zweimal im Rennen und im Training "
             "deine Referenzzeit beim Losfahren."),
            ("Sprit ehrlich gerechnet:", "Der Verbrauch aus Training und Quali ist der Startwert im Rennen. Die Crew sagt, ob gemessen, "
             "hochgerechnet oder geschätzt."),
            ("iRacing im Detail:", "Schaden mit Reparaturzeit, Reifenbild beim Boxenhalt und Vorfallpunkte nach Renndritteln."),
        ],
        "new_box": ("<b>Neu in Alpha {v}:</b> Echtzeit am Funk: Platzwechsel und Druck von hinten kommen vor Restzeit "
                    "und Einordnungen, wartende Abstandsberichte werden mit frischen Werten neu gebaut, alte Abstände entfallen. "
                    "Die KI formuliert Zweikämpfe in höchstens 1,5 s, und feste Sätze bis 110 Zeichen kosten nur einmal Credits. "
                    "Alle Neuerungen: README_DE.md."),
    },
    "en": {
        "file": "GUIDE_RRCA_EN.pdf",
        "footer": "RRCA Alpha {v} | Free test version | 10 December 2026",
        "cover_footer": "RRCA Alpha {v} | 10 Dec 2026",
        "cover_title": "Read this first",
        "cover_sub": "Free test version Alpha {v} | 10 December 2026",
        "cover": [
            ("About this guide",
             "The following 16 pages walk you through setup and use step by step. Page 2 sums up what has been added since Alpha "
             "0.32. Pages 3 and 4 show radio language, radio commands and the spotter, page 13 the radio reports. The screenshots "
             "come from the 7 and 24 November 2026 versions; the menus and steps shown still apply. Every change, version by "
             "version, is listed in README_EN.md."),
            ("Download and installation",
             "Download: github.com/JoshuaGerke/RobertsCrewChiefAdvanced under “Releases”. Extract the entire ZIP into a new folder, "
             "for example C:\\Simracing\\RRCA, and start CrewChiefV4.exe there. RRCA uses its own folders for profiles and sounds; "
             "your normal Crew Chief stays untouched. Do not run both for the same sim at once, and do not install a Crew Chief "
             "update over the RRCA folder. RRCA announces new official versions at startup and updates itself once you confirm."),
            ("Crew Chief voice commands and crew radio commands",
             "RRCA does not ship Microsoft’s Microsoft.Speech.dll. Crew Chief’s classic English voice commands therefore use the "
             "Windows speech recogniser. Install English with speech recognition in Windows under Settings → Time &amp; language → "
             "Language &amp; region. Ben, Mik and Sara do not need this: they listen via their own radio button and cloud speech "
             "recognition. “Spotter off” and “spotter on” only switch Sara’s side calls (left, right, clear) and work in German, "
             "English and Spanish (page 3)."),
            ("Your own radio lines",
             "The fixed radio lines for each radio language sit beside the EXE: Rennfunk.de.json, Rennfunk.en.json and "
             "Rennfunk.es.json. You can edit them while RRCA is closed. If a file is invalid, the built-in lines apply. An update "
             "overwrites these files, so back up your own changes first."),
            ("Costs, keys and bug reports",
             "RRCA is free. AI and voices need your own OpenRouter and ElevenLabs accounts; using them may cost money. Your keys are "
             "stored encrypted in your Windows profile and are never shipped with the package. Please report bugs with the version "
             "(VERSION.txt in the package), sim, track, time and the call you heard in the RRCA thread on forum.virtualracing.org."),
        ],
        "crew_title": "Your AI crew for Crew Chief",
        "crew_sub": "What it is, what you need and how to get from extraction to your first radio call.",
        "crew_intro": "RRCA adds Ben, Mik and Sara to Crew Chief. The crew evaluates available simulation data, prioritises confirmed "
                      "events and combines local calls with AI conversations and your chosen, natural-sounding voices.",
        "crew_box_title": "Crew Chief remains the foundation",
        "crew_box": "The classic Crew Chief window and RRCA belong to the same extended application. The old window can remain "
                    "minimised in the background. Do not start a second Crew Chief alongside it.",
        "roles_title": "The three roles",
        "roles": ["<b>Ben:</b> race watching and strategy, the cars ahead and behind, answers to general questions.",
                  "<b>Mik:</b> car, tyres, fuel, damage and technical matters.",
                  "<b>Sara:</b> spotter for left, right and clear, plus yellows, crashes, spins, stopped and slow cars up to 200 m ahead, "
                  "the safety car, and pit stops and retirements across the whole field."],
        "test_title": "Before your first test",
        "test": "Alpha software can give incorrect, late or missing calls. It is tested continuously in real races in iRacing, "
                "Automobilista 2, RaceRoom and Le Mans Ultimate; other sims are less tested. Radio and Sara speak German, English "
                "or Spanish (AI &amp; radio → Radio language); the interface offers DE/EN/ES.",
        "crew_note": "Free, non-commercial hobby project based on Crew Chief V4 (Britton IT Ltd, MIT). Thank you to its developers. "
                     "Additional personal permission from the developers has not been documented. External AI and voice services "
                     "may cost money.",
        "new_title": "New since Alpha 0.32: only what's proven, plenty of variety",
        "new_sub": "What has been added up to Alpha {v}. Works the same in every sim unless stated otherwise.",
        "new": [
            ("Sara only warns about real hazards:", "spins, stopped and truly slow cars up to 200 m ahead, never in the pit lane. "
             "Braking for a corner is no hazard. A yellow names the driver who is the hazard."),
            ("Spotter off means only the spotter:", "left, right and clear go quiet. Traffic, hazards, yellows and the safety car "
             "keep coming."),
            ("Much more variety:", "every call has 6 to 8 versions in German, English and Spanish. The crew avoids the ones you "
             "heard last."),
            ("Best laps across the field:", "by name and with the gap to your best, top speed twice per race, and in practice "
             "your reference lap when you head out."),
            ("Honest fuel maths:", "consumption from practice and qualifying is the starting value in the race. The crew says "
             "whether it is measured, projected or estimated."),
            ("iRacing in detail:", "damage with repair time, tyre picture at the pit stop and incident points by thirds of the "
             "race."),
        ],
        "new_box": ("<b>New in Alpha {v}:</b> Real time on the radio: position changes and pressure from behind come "
                    "before time left and analysis, waiting gap reports are rebuilt with fresh numbers, stale gaps are dropped. "
                    "The AI words battles in at most 1.5 s, and fixed sentences up to 110 characters cost credits only once. "
                    "Every change: README.md."),
    },
    "es": {
        "file": "GUIA_RRCA_ES.pdf",
        "footer": "RRCA Alpha {v} | Versión de prueba gratuita | 10 de diciembre de 2026",
        "cover_footer": "RRCA Alpha {v} | 10.12.2026",
        "cover_title": "Lee esto primero",
        "cover_sub": "Versión de prueba gratuita Alpha {v} | 10 de diciembre de 2026",
        "cover": [
            ("Sobre esta guía",
             "Las 16 páginas siguientes explican paso a paso la configuración y el uso. La página 2 resume lo que se ha añadido desde "
             "Alpha 0.32. Las páginas 3 y 4 muestran idioma, órdenes por radio y spotter, la página 13 los informes por radio. Las "
             "capturas proceden de las versiones del 7 y del 24 de noviembre de 2026; los menús y pasos que muestran siguen siendo "
             "válidos. Todas las novedades, versión a versión, están en README_ES.md."),
            ("Descarga e instalación",
             "Descarga: github.com/JoshuaGerke/RobertsCrewChiefAdvanced en “Releases”. Extrae todo el ZIP en una carpeta nueva, por "
             "ejemplo C:\\Simracing\\RRCA, e inicia allí CrewChiefV4.exe. RRCA usa carpetas propias para perfiles y sonidos; tu Crew "
             "Chief habitual no se modifica. No uses ambos a la vez con el mismo simulador ni instales una actualización de Crew "
             "Chief sobre la carpeta de RRCA. RRCA avisa al iniciar de las nuevas versiones oficiales y se actualiza solo cuando lo "
             "confirmas."),
            ("Comandos de voz de Crew Chief y órdenes del equipo",
             "RRCA no incluye Microsoft.Speech.dll de Microsoft. Por eso, los comandos de voz clásicos en inglés de Crew Chief usan "
             "el reconocimiento de voz de Windows. Instala el inglés con reconocimiento de voz en Configuración → Hora e idioma → "
             "Idioma y región. Ben, Mik y Sara no lo necesitan: escuchan mediante su propio botón de radio y el reconocimiento de voz "
             "en la nube. «Spotter apagado» y «Spotter activado» solo cambian los avisos laterales de Sara (izquierda, derecha, "
             "libre) y funcionan en alemán, inglés y español (página 3)."),
            ("Tus propias frases de radio",
             "Junto al EXE están las frases fijas de cada idioma de radio: Rennfunk.de.json, Rennfunk.en.json y Rennfunk.es.json. "
             "Puedes editarlas con RRCA cerrado. Si un archivo no es válido, se usan las frases integradas. Una actualización "
             "sobrescribe estos archivos, así que guarda antes una copia de tus cambios."),
            ("Costes, claves e informes de errores",
             "RRCA es gratuito. La IA y las voces requieren tus propias cuentas de OpenRouter y ElevenLabs; su uso puede costar "
             "dinero. Tus claves se guardan cifradas en tu perfil de Windows y nunca se incluyen en el paquete. Informa de errores "
             "con la versión (VERSION.txt en el paquete), simulador, circuito, hora y el mensaje escuchado en el hilo de RRCA en "
             "forum.virtualracing.org."),
        ],
        "crew_title": "Tu equipo de IA para Crew Chief",
        "crew_sub": "Qué es, qué necesitas y cómo pasar de extraer el ZIP a tu primer mensaje de radio.",
        "crew_intro": "RRCA añade Ben, Mik y Sara a Crew Chief. El equipo evalúa los datos disponibles del simulador, prioriza "
                      "eventos confirmados y combina avisos locales con conversaciones de IA y voces naturales elegidas por ti.",
        "crew_box_title": "Crew Chief sigue siendo la base",
        "crew_box": "La ventana clásica de Crew Chief y RRCA pertenecen a la misma aplicación ampliada. La ventana antigua puede "
                    "permanecer minimizada. No hace falta iniciar un segundo Crew Chief en paralelo.",
        "roles_title": "Los tres miembros",
        "roles": ["<b>Ben:</b> observa la carrera y la estrategia, coches de delante y detrás, respuestas a preguntas generales.",
                  "<b>Mik:</b> coche, neumáticos, combustible, daños y técnica.",
                  "<b>Sara:</b> spotter para izquierda, derecha y libre, además de amarillas, accidentes, trompos, coches parados y "
                  "lentos hasta 200 m por delante, safety car, y paradas y abandonos de toda la parrilla."],
        "test_title": "Antes de la primera prueba",
        "test": "El software alfa puede emitir mensajes incorrectos, tardíos o ausentes. Se prueba continuamente en carreras reales "
                "en iRacing, Automobilista 2, RaceRoom y Le Mans Ultimate; los demás simuladores están menos probados. La radio y "
                "Sara hablan alemán, inglés o español (IA y radio → Idioma de la radio); la interfaz ofrece DE/EN/ES.",
        "crew_note": "Proyecto personal gratuito y no comercial basado en Crew Chief V4 (Britton IT Ltd, MIT). Gracias a sus "
                     "desarrolladores. No consta un permiso personal adicional de estos. Los servicios externos de IA y voces "
                     "pueden tener coste.",
        "new_title": "Novedades desde Alpha 0.32: solo lo comprobado, mucha variedad",
        "new_sub": "Lo que se ha añadido hasta Alpha {v}. Igual en todos los simuladores salvo que se indique.",
        "new": [
            ("Sara solo avisa de peligros comprobados:", "trompos, coches parados o realmente lentos hasta 200 m por delante, nunca en el "
             "pit lane. Frenar antes de una curva no es un peligro. La amarilla nombra al piloto que es el peligro."),
            ("Spotter apagado es solo el spotter:", "izquierda, derecha y libre se callan. Tráfico, peligros, amarillas y safety "
             "car siguen llegando."),
            ("Mucha más variedad:", "cada aviso tiene de 6 a 8 versiones en alemán, inglés y español. El equipo evita las que has "
             "oído hace poco."),
            ("Mejores vueltas de toda la parrilla:", "con nombre y diferencia con tu mejor vuelta, velocidad punta dos veces por "
             "carrera y, en entrenamientos, tu vuelta de referencia al salir."),
            ("Combustible con cuentas honestas:", "el consumo de entrenamientos y clasificación es el valor inicial en carrera. El "
             "equipo dice si está medido, proyectado o estimado."),
            ("iRacing en detalle:", "daños con tiempo de reparación, estado de neumáticos en la parada y puntos de incidente por "
             "tercios de carrera."),
        ],
        "new_box": ("<b>Novedad en Alpha {v}:</b> Tiempo real en la radio: los cambios de posición y la presión desde "
                    "atrás llegan antes del tiempo restante y los análisis, los informes de diferencias que esperan se rehacen con "
                    "valores frescos y las diferencias viejas se descartan. La IA redacta los duelos en 1,5 s como máximo, y las frases "
                    "fijas de hasta 110 caracteres solo cuestan créditos una vez. "
                    "Todas las novedades: README_ES.md."),
    },
}


def styles():
    base = dict(fontName="DejaVu", textColor=DARK)
    return {
        "body": ParagraphStyle("body", fontSize=10.3, leading=14.2, **base),
        "h": ParagraphStyle("h", fontName="DejaVu-Bold", fontSize=13, leading=16, textColor=DARK, spaceBefore=5, spaceAfter=4),
        "h14": ParagraphStyle("h14", fontName="DejaVu-Bold", fontSize=14, leading=18, textColor=DARK, spaceAfter=6),
        "small": ParagraphStyle("small", fontName="DejaVu", fontSize=8.2, leading=11, textColor=MUTED),
        "item": ParagraphStyle("item", fontSize=10.1, leading=14, **base),
    }


def footer(c, text, page_no=None):
    c.setFillColor(WHITE)
    c.rect(30, 6, 560, 20, stroke=0, fill=1)
    c.setFillColor(MUTED)
    c.setFont("DejaVu", 8)
    c.drawString(35, H - 577.5, text)
    if page_no is not None:
        c.drawRightString(807, H - 577.5, str(page_no))


def header_bar(c, title):
    c.setFillColor(DARK)
    c.rect(0, H - 58, W, 58, stroke=0, fill=1)
    c.setFillColor(LIME)
    c.rect(0, H - 61, W, 3, stroke=0, fill=1)
    c.setFillColor(WHITE)
    c.setFont("DejaVu-Bold", 18)
    c.drawString(35, H - 38, title)


def flow(c, items, x, top, width, height):
    frame = Frame(x, H - top - height, width, height, leftPadding=0, rightPadding=0, topPadding=0, bottomPadding=0, showBoundary=0)
    frame.addFromList([KeepInFrame(width, height, items, mode="error")], c)


def cover_page(c, t, st):
    v = VERSION
    c.setFillColor(COVER)
    c.rect(0, H - 100, W, 100, stroke=0, fill=1)
    c.setFillColor(LIME)
    c.setFont("DejaVu-Bold", 22)
    c.drawString(35, H - 44, t["cover_title"])
    c.setFillColor(WHITE)
    c.setFont("DejaVu", 10)
    c.drawString(35, H - 66, t["cover_sub"].format(v=v))
    c.drawImage(LOGO, 633, H - 78, width=108, height=54)
    items = []
    for heading, body in t["cover"]:
        items += [Paragraph(heading, st["h"]), Paragraph(body, st["body"]), Spacer(1, 3)]
    flow(c, items, 36, 118, 770, 440)
    footer(c, t["cover_footer"].format(v=v))


def crew_page(c, t, st):
    v = VERSION
    header_bar(c, t["crew_title"])
    flow(c, [Paragraph(t["crew_sub"], st["small"])], 35, 78, 770, 14)
    flow(c, [Paragraph(t["crew_intro"], st["item"])], 35, 110, 772, 34)
    c.setFillColor(SOFT)
    c.roundRect(35, H - 238, 772, 90, 6, stroke=0, fill=1)
    flow(c, [Paragraph(t["crew_box_title"], st["h14"]), Paragraph(t["crew_box"], st["item"])], 49, 160, 744, 72)
    flow(c, [Paragraph(t["roles_title"], st["h14"])] + [Paragraph(r, st["item"]) for r in t["roles"]], 35, 256, 380, 120)
    flow(c, [Paragraph(t["test_title"], st["h14"]), Paragraph(t["test"], st["item"])], 433, 256, 374, 120)
    c.drawImage(LOGO, 359, H - 445, width=124, height=62)
    flow(c, [Paragraph(t["crew_note"], st["small"])], 35, 465, 772, 30)
    footer(c, t["footer"].format(v=v), 1)


def news_page(c, t, st):
    v = VERSION
    header_bar(c, t["new_title"])
    flow(c, [Paragraph(t["new_sub"].format(v=v), st["small"])], 35, 78, 770, 14)
    for i, (bold, rest) in enumerate(t["new"]):
        col, row = divmod(i, 3)
        x = 35 if col == 0 else 434
        top = 108 + row * 68
        c.setFillColor(BADGE)
        c.circle(x + 10, H - top - 10, 10, stroke=0, fill=1)
        c.setFillColor(WHITE)
        c.setFont("DejaVu-Bold", 10)
        c.drawCentredString(x + 10, H - top - 13.5, str(i + 1))
        flow(c, [Paragraph("<b>%s</b> %s" % (bold, rest), st["item"])], x + 30, top + 1, 340, 60)
    c.setFillColor(SOFT)
    c.rect(35, H - 548, 772, 70, stroke=0, fill=1)
    flow(c, [Paragraph(t["new_box"].format(v=v), st["item"])], 50, 490, 742, 52)
    footer(c, t["footer"].format(v=v), 2)


def overlay_footer(text, page_no):
    buf = io.BytesIO()
    c = canvas.Canvas(buf, pagesize=(W, H))
    c.setFillColor(WHITE)
    c.rect(30, H - 584, 330, 18, stroke=0, fill=1)
    c.setFillColor(MUTED)
    c.setFont("DejaVu", 8)
    c.drawString(35, H - 577.5, text)
    c.save()
    buf.seek(0)
    return PdfReader(buf).pages[0]


def build(lang, src_dir, out_dir):
    t, st = TEXT[lang], styles()
    buf = io.BytesIO()
    c = canvas.Canvas(buf, pagesize=(W, H))
    for draw in (cover_page, crew_page, news_page):
        draw(c, t, st)
        c.showPage()
    c.save()
    buf.seek(0)
    fresh = PdfReader(buf)
    old = PdfReader(os.path.join(src_dir, t["file"]))
    if len(old.pages) != 17:
        raise SystemExit("%s: 17 Seiten erwartet, gefunden %d" % (t["file"], len(old.pages)))
    out = PdfWriter()
    for page in fresh.pages:
        out.add_page(page)
    for index in range(3, len(old.pages)):
        page = out.add_page(old.pages[index])
        page.merge_page(overlay_footer(t["footer"].format(v=VERSION), index))
    out.add_metadata({"/Title": "RRCA – " + t["cover_title"], "/Producer": "pypdf"})
    out.compress_identical_objects(remove_duplicates=True, remove_unreferenced=True)
    target = os.path.join(out_dir, t["file"])
    with open(target + ".tmp", "wb") as handle:
        out.write(handle)
    os.replace(target + ".tmp", target)
    print("geschrieben:", target)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--fonts", default="/usr/share/fonts/truetype/dejavu")
    parser.add_argument("--src", default=HERE)
    parser.add_argument("--out", default=HERE)
    args = parser.parse_args()
    pdfmetrics.registerFont(TTFont("DejaVu", os.path.join(args.fonts, "DejaVuSans.ttf")))
    pdfmetrics.registerFont(TTFont("DejaVu-Bold", os.path.join(args.fonts, "DejaVuSans-Bold.ttf")))
    from reportlab.lib.fonts import addMapping
    addMapping("DejaVu", 0, 0, "DejaVu")
    addMapping("DejaVu", 1, 0, "DejaVu-Bold")
    for lang in ("de", "en", "es"):
        build(lang, args.src, args.out)


if __name__ == "__main__":
    sys.exit(main())
