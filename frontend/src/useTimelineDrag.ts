import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type KeyboardEvent as ReactKeyboardEvent } from 'react';
import { clock, timestamp } from './data';
import { snapMinutes, type MoveItem, type DropTarget } from './moveRules';

interface Preview extends DropTarget { item: MoveItem; error: string | null }
interface Gesture { item: MoveItem; x: number; y: number; offset: number; active: boolean; pointer: number; element: HTMLElement }

export function useTimelineDrag(date: string, validate: (item: MoveItem, target: DropTarget) => string | null, commit: (item: MoveItem, target: DropTarget) => Promise<void>) {
  const [preview, setPreview] = useState<Preview | null>(null);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState<{text: string; error: boolean} | null>(null);
  const root = useRef<HTMLDivElement>(null);
  const gesture = useRef<Gesture | null>(null);
  const latest = useRef<Preview | null>(null);
  const locked = useRef(false);
  const suppressClick = useRef(0);
  const callbacks = useRef({date, validate, commit}); callbacks.current = {date, validate, commit};

  async function finish(value: Preview) {
    if (value.error) { setNotice({text: value.error, error: true}); return; }
    if (value.postId === value.item.postId && Date.parse(value.startsAt) === Date.parse(value.item.value.startsAt)) return;
    locked.current = true; setSaving(true); setNotice(null);
    try { await callbacks.current.commit(value.item, {postId:value.postId,startsAt:value.startsAt,endsAt:value.endsAt}); setNotice({text: `Перенесено на ${clock(value.startsAt)}–${clock(value.endsAt)}.`, error: false}); }
    catch (e) { setNotice({text: (e as Error).message || 'Перенос не сохранён. Попробуйте ещё раз.', error: true}); }
    finally { locked.current = false; setSaving(false); }
  }
  const finishRef=useRef(finish);finishRef.current=finish;

  useEffect(() => {
    let frame=0;let point={x:0,y:0};let previousSelection='';
    const clean = () => {
      const g=gesture.current;gesture.current=null;latest.current=null;setPreview(null);cancelAnimationFrame(frame);
      if(g?.active){document.body.style.userSelect=previousSelection;suppressClick.current=Date.now()+500;}
      if(g?.element.hasPointerCapture(g.pointer))g.element.releasePointerCapture(g.pointer);
    };
    const update = () => {
      const g=gesture.current;if(!g?.active)return;
      const lanes=Array.from(root.current?.querySelectorAll<HTMLElement>('[data-drop-post]')||[]);
      const lane=lanes.find(l=>{const r=l.getBoundingClientRect();return point.y>=r.top&&point.y<=r.bottom&&point.x>=r.left&&point.x<=r.right;});
      if(!lane){latest.current=null;setPreview(null);return;}
      const rect=lane.getBoundingClientRect();
      const minute=snapMinutes(480+(point.x-rect.left)/rect.width*720-g.offset);
      const base=Date.parse(timestamp(callbacks.current.date,'00:00'));
      const startsAt=new Date(base+minute*60000).toISOString();
      const endsAt=new Date(Date.parse(startsAt)+Date.parse(g.item.value.endsAt)-Date.parse(g.item.value.startsAt)).toISOString();
      const target={postId:lane.dataset.dropPost!,startsAt,endsAt};
      const value={...target,item:g.item,error:callbacks.current.validate(g.item,target)};
      latest.current=value;setPreview(value);
    };
    const autoScroll=()=>{
      if(!gesture.current?.active)return;
      const scroll=root.current;const r=scroll?.getBoundingClientRect();
      if(scroll&&r){if(point.x>r.right-35)scroll.scrollLeft+=8;else if(point.x<r.left+35)scroll.scrollLeft-=8;}
      if(point.y>window.innerHeight-40)window.scrollBy(0,8);else if(point.y<40)window.scrollBy(0,-8);
      update();frame=requestAnimationFrame(autoScroll);
    };
    const move=(e:PointerEvent)=>{
      const g=gesture.current;if(!g||e.pointerId!==g.pointer)return;point={x:e.clientX,y:e.clientY};
      if(!g.active&&Math.hypot(point.x-g.x,point.y-g.y)<6)return;
      if(!g.active){g.active=true;previousSelection=document.body.style.userSelect;document.body.style.userSelect='none';setNotice(null);g.element.setPointerCapture(e.pointerId);frame=requestAnimationFrame(autoScroll);}
      e.preventDefault();update();
    };
    const up=(e:PointerEvent)=>{if(gesture.current?.pointer!==e.pointerId)return;const value=latest.current;const active=gesture.current.active;clean();if(active&&value)void finishRef.current(value);};
    const cancel=()=>{if(gesture.current?.active)setNotice({text:'Перенос отменён.',error:false});clean();};
    const key=(e:KeyboardEvent)=>{if(e.key==='Escape'&&gesture.current){e.preventDefault();cancel();}};
    window.addEventListener('pointermove',move,{passive:false});window.addEventListener('pointerup',up);window.addEventListener('pointercancel',cancel);window.addEventListener('blur',cancel);window.addEventListener('keydown',key);
    return()=>{clean();window.removeEventListener('pointermove',move);window.removeEventListener('pointerup',up);window.removeEventListener('pointercancel',cancel);window.removeEventListener('blur',cancel);window.removeEventListener('keydown',key);};
  },[date]);
  // Changing the day cancels any pending pointer gesture instead of moving into a different date.


  function bind(item: MoveItem, allowed: boolean) {
    return {
      'data-drag-id': item.value.id,
      'aria-describedby': 'timeline-drag-help',
      'aria-disabled': saving || undefined,
      onPointerDown: (e: ReactPointerEvent<HTMLButtonElement>) => {
        if(!allowed||locked.current||e.button!==0)return;
        const lane=e.currentTarget.closest<HTMLElement>('[data-drop-post]');if(!lane)return;
        const rect=lane.getBoundingClientRect();
        const base=Date.parse(timestamp(callbacks.current.date,'00:00'));
        const start=(Date.parse(item.value.startsAt)-base)/60000;
        gesture.current={item,x:e.clientX,y:e.clientY,offset:480+(e.clientX-rect.left)/rect.width*720-start,active:false,pointer:e.pointerId,element:e.currentTarget};
      },
      onKeyDown: (e: ReactKeyboardEvent<HTMLButtonElement>) => {
        if(!allowed||locked.current||!e.altKey||!['ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(e.key))return;
        e.preventDefault();
        const ids=Array.from(root.current?.querySelectorAll<HTMLElement>('[data-drop-post]')||[]).map(l=>l.dataset.dropPost!);
        const index=ids.indexOf(item.postId);
        const postId=e.key==='ArrowUp'?ids[index-1]:e.key==='ArrowDown'?ids[index+1]:item.postId;if(!postId)return;
        const offset=e.key==='ArrowLeft'?-15:e.key==='ArrowRight'?15:0;
        const target={postId,startsAt:new Date(Date.parse(item.value.startsAt)+offset*60000).toISOString(),endsAt:new Date(Date.parse(item.value.endsAt)+offset*60000).toISOString()};
        suppressClick.current=Date.now()+500;void finishRef.current({...target,item,error:callbacks.current.validate(item,target)});
      },
    };
  }
  return {root,preview,saving,notice,bind,canClick:()=>!locked.current&&Date.now()>suppressClick.current};
}
