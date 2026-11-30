# FarSprite: только Scene view, горизонтально

## Запрос пользователя
Иконки волков нужны только в Scene view для отладки, не в Game view; должны лежать горизонтально на земле. Менять только FarSprite, размер не уменьшать.

## Конкретные изменения
- `Assets/Alan_Fury/VRAGI/Fury/VAUK.prefab`: FarSprite localRotation `(0, 0, 0)` → `(90, 0, 0)`, quaternion `{x: 0.7071068, y: 0, z: 0, w: 0.7071068}`; localEulerAnglesHint синхронизирован. localPosition `(0, 0, 0)` → `(0, 0.02, 0)`.
- В том же префабе `WolfDuty.farSprite`: отсутствовал → `{fileID: 3754815940836109358}` (GameObject FarSprite). FarSprite `m_IsActive: 1` → `0`, чтобы не было вспышки SpriteRenderer перед ApplyLook.
- `Assets/Alan_Fury/VRAGI/Fury/WolfDuty.cs`: ApplyLook `farSprite.SetActive(!inZone)` → `farSprite.SetActive(false)`. Tooltip обновлён. CacheBody уже исключает FarSprite и его дочерние renderer'ы; логика модели не менялась.
- Добавлен OnDrawGizmos: выход при `Camera.current == null` или `cameraType != CameraType.SceneView`. Вместо текстуры рисуется простой плоский маркер через Gizmos.DrawCube с толщиной 0.01 по локальной Z, с позицией/мировой ротацией/масштабом FarSprite. Размер берётся из sprite.bounds, цвет из SpriteRenderer; без спрайта — единичный квад с масштабом FarSprite. Gizmos.matrix/color восстанавливаются. Маркер доступен и при неактивном FarSprite, без выделения волка.
- Scale FarSprite `(1, 1, 1)` и родителя VAUK `(2, 2, 2)` оставлены без изменений. Спрайт и слой не менялись.

## Границы и проверка
DrawFarCircle, HUD/windup, WerewolfNoticeIndicator, Tracks/ и Fauna/ не тронуты. Коммит не создавался. Сохранены исходные LF/UTF-8 без BOM. Проверены diff, ссылка fileID, исключение из CacheBody, единственный SetActive(false), SceneView-фильтр и неизменность scale. Проверка в Unity Editor/компиляция не запускались.
