# History Combat Simulation

[**English**](README.md)

> [!IMPORTANT]
> **Официальная поддержка плагинов в Hearthstone Deck Tracker (HDT) отключена 30 ноября 2026 года.**
>
> В версиях HDT 1.61+ этот плагин работает в связке с **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader)** (портативный лаунчер для Windows x64, не требует прав администратора).
>
> [Скачать HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader/releases/latest) · [Официальное объявление HearthSim](https://help.hearthsim.net/en/articles/18470784-what-s-changing-about-plugins-in-hdt)

HistoryCombatSimulation позволяет сравнивать реальный исход каждого боя в одиночных Полях сражений с шансами на победу, ничью и поражение, рассчитанными Bob's Buddy.

Это плагин для [Hearthstone Deck Tracker](https://github.com/HearthSim/Hearthstone-Deck-Tracker), который выводит историю боёв текущего матча в настраиваемом оверлее.

Поддерживается версия HDT для Windows.

![HistoryCombatSimulation](images/image.jpg)

## Возможности

* Показывает номер хода, героя оппонента, шансы Bob's Buddy (победа / ничья / поражение) и фактический исход боя
* Опциональная колонка урона в бою
* Обычный и компактный режимы отображения
* Настраиваемые маркеры аномалий для исходов, отличающихся от наиболее вероятного результата симуляции
* Настраиваемое количество видимых строк
* История боёв хранится только в оперативной памяти

## Как пользоваться

Включите плагин и начните матч в одиночных Полях сражений.

Плагин читает результаты Bob's Buddy, которые уже рассчитывает HDT, и не запускает отдельную симуляцию.

История завершённых боёв остаётся на экране после окончания матча и очищается при старте следующего.

## Маркеры аномалий

Маркер аномалии появляется, когда не сбывается наиболее вероятный исход по симуляции.

В строгом режиме (по умолчанию):

* `!` — фактический исход отличался от единственного наиболее вероятного результата
* `!!` — у ожидаемого результата был шанс не ниже 80%
* `!!!` — у ожидаемого результата был шанс не ниже 95%

Если наибольший шанс делят два или более исхода, маркер не показывается.

Обычный режим использует настраиваемые пороги процентов и ставит маркер только тогда, когда у одного исхода шанс выше 50%. Маркеры лишь показывают необычность исхода относительно симуляции.

## Отсутствующие данные симуляции

HistoryCombatSimulation принимает только полные проценты победы, ничьей и поражения от Bob's Buddy. Пустые или неполные результаты оставляются пустыми вместо нулей.

Поддерживаются только одиночные Поля сражений (Solo Battlegrounds); частичные симуляции Duos игнорируются.

## Настройка

Откройте в окне HDT:

`PLUGINS -> History Combat Simulation -> Settings` (или `PLUGINS -> Управление плагинами... -> History Combat Simulation -> Settings`)

Доступные настройки:

* Обычный или компактный макет
* Расположение слева или справа, горизонтальное и вертикальное смещение
* Размер и прозрачность оверлея
* Режим фона (полный, только заголовок, прозрачный) и его прозрачность
* Количество видимых строк
* Строгий режим аномалий и пользовательские пороги
* Сводка «ожидаемый vs фактический»
* Маркеры аномалий, колонка урона, портреты героев
* Предпросмотр оверлея (`Overlay preview`)
* Скрытие, когда Hearthstone не в фокусе
* Блокировка позиции и сброс визуальных настроек

Пока позиция разблокирована, оверлей можно перетаскивать мышкой. Чтобы настроить внешний вид до начала матча, включите **Overlay preview**.

## Установка (HDT 1.61+)

Поскольку 30 ноября 2026 года официальная поддержка плагинов в Hearthstone Deck Tracker была отключена, плагин устанавливается и запускается через **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader)**:

1. Скачайте последний релиз плагина:
   https://github.com/numbereleven-a/HDT-HistoryCombatSimulation/releases/latest
2. Распакуйте `HistoryCombatSimulation.dll` в `%appdata%\HearthstoneDeckTracker\Plugins` (или в `%appdata%\HearthstoneDeckTracker\Plugins\HistoryCombatSimulation`).
3. Скачайте и распакуйте **[HDT-Plugin-Loader](https://github.com/numbereleven-a/HDT-Plugin-Loader/releases/latest)** в любую удобную папку.
4. Запустите HDT через `HDT-Plugin-Loader.exe` — управление и настройки плагина появятся в верхнем меню **`PLUGINS`**.

Если плагин не появился, откройте **Свойства** файла `HistoryCombatSimulation.dll` и нажмите **Разблокировать**.

## Скачать

[![GitHub Latest](https://img.shields.io/github/v/release/numbereleven-a/HDT-HistoryCombatSimulation)](https://github.com/numbereleven-a/HDT-HistoryCombatSimulation/releases/latest)
[![GitHub Downloads](https://img.shields.io/github/downloads/numbereleven-a/HDT-HistoryCombatSimulation/total)](https://github.com/numbereleven-a/HDT-HistoryCombatSimulation/releases)

## ☕ Поддержать разработку

Если проект оказался полезен, вы можете поддержать его дальнейшее развитие.

- **Boosty** — [boosty.to/numbereleven](https://boosty.to/numbereleven)
- **Telegram Wallet** — USDT в сети TON

![QR-код кошелька TON](.github/assets/TON.png)

~~~
UQCPR4mSZ_FgQ54Ng-0pHg8ZuBA3OtPQFccw9CKCyFGWBPFU
~~~

Спасибо за поддержку!
