import { overlap, type Block, type Catalog, type Interval, type Schedule, type Slot } from './data.ts';

export type MoveItem = { kind: 'slot'; postId: string; value: Slot } | { kind: 'block'; postId: string; value: Block };
export interface DropTarget extends Interval { postId: string }
export const snapMinutes = (value: number) => Math.round(value / 15) * 15;

// Validate against the complete schedule, never the filtered visible rows.
export function moveError(item: MoveItem, target: DropTarget, schedule: Schedule, catalog: Catalog, live: boolean, admin: boolean): string | null {
  const post = schedule.posts.find(p => p.id === target.postId);
  if (!post?.isActive) return 'Этот пост отключён.';
  if (catalog.timeZone !== 'Europe/Moscow') return 'Часовой пояс сервера не совпадает с интерфейсом.';
  if (Date.parse(target.startsAt) >= Date.parse(target.endsAt)) return 'Некорректный интервал.';
  if (live && (Date.parse(item.value.startsAt) <= Date.now() || Date.parse(target.startsAt) <= Date.now())) return 'Начавшиеся работы и перенос в прошлое недоступны.';
  if (item.kind === 'block' && !admin) return 'Блокировки может переносить только администратор.';
  if (item.kind === 'slot') {
    if (item.value.status !== 'planned') return 'Перенос доступен только для запланированного обслуживания.';
    if (!item.value.works.every(w => catalog.capabilities.some(c => c.postId === target.postId && c.workTypeId === w.workTypeId))) return 'Пост не поддерживает эти работы.';
    if (!post.workingIntervals.some(w => Date.parse(w.startsAt) <= Date.parse(target.startsAt) && Date.parse(w.endsAt) >= Date.parse(target.endsAt))) return 'Интервал выходит за рабочий график поста.';
  }
  if (post.blocks.some(b => !(item.kind === 'block' && b.id === item.value.id) && overlap(b, target))) return 'В этом интервале пост заблокирован.';
  if (schedule.posts.some(p => p.slots.some(s => !(item.kind === 'slot' && s.id === item.value.id) && (p.id === target.postId || (item.kind === 'slot' && s.vehicleId === item.value.vehicleId)) && overlap(s, target)))) return 'В это время пост или автомобиль уже занят.';
  return null;
}
