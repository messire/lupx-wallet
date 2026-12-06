# Интерфейс v3 — система визуальных сред (issue #53)

Статус: **этап A** — материалы на визуальное ревью владельца. Код приложения пока не менялся.

| Документ | Что внутри |
|---|---|
| [01-inventory.md](01-inventory.md) | Все маршруты, redirects, deep links, экраны, действия, диалоги и состояния текущего UI; база функциональной матрицы |
| [02-current-theming.md](02-current-theming.md) | Как устроены темы сейчас (v0.11.0) и что придётся менять; файлы с `premium-fintech` |
| [03-theme-system.md](03-theme-system.md) | Система тем v3: каталог, структура кода, слоты, motion, проверка, как добавить тему, план этапов B–D |
| [themes/](themes/) | Арт-дирекция каждой из 8 тем: метафоры, палитра с контрастом, типографика, композиция, состояния, motion-профиль, что требует renderer |
| [mockups/](mockups/) | HTML-макеты 8 тем × 11 экранов, desktop и mobile; галерея `mockups/index.html`, снимки — `mockups/shared/capture.mjs` |

Решение — [ADR-0015](../../architecture/adr/0015-ui-v3-theme-system.md) (предложено). Прежняя система — [v2/](../v2/) и [ADR-0011](../../architecture/adr/0011-ui-v2-themes-and-navigation.md).

## Как посмотреть макеты

```
cd docs/design/v3/mockups && python3 -m http.server 8080
# открыть http://localhost:8080/ — галерея: экран, размер, режим движения
```
