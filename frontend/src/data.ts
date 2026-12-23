export interface Vehicle { id: string; brand: string; model: string; plateNumber: string | null; vin?: string | null; year?: number | null; isActive: boolean }
export interface WorkType { id: string; name: string; defaultDurationMinutes: number; isActive: boolean }
export interface Work { id: string; workTypeId: string; nameSnapshot: string; plannedDurationMinutes: number; reservationId?: string }
export interface Post { id: string; name: string; description?: string; isActive: boolean }
export interface Hours { postId: string; dayOfWeek: number; startTime: string; endTime: string }
export interface Catalog { timeZone: string; vehicles: Vehicle[]; posts: Post[]; workTypes: WorkType[]; capabilities: {postId: string; workTypeId: string}[]; workingHours: Hours[] }
export interface Slot { id: string; sessionId: string; vehicleId: string; vehicle: Vehicle; startsAt: string; endsAt: string; status: string; version: number; works: Work[]; comment?: string }
export interface Interval { startsAt: string; endsAt: string }
export interface Block extends Interval { id: string; reason: string }
export interface Row extends Post { slots: Slot[]; blocks: Block[]; workingIntervals: Interval[]; freeIntervals: Interval[] }
export interface Schedule { timeZone: string; posts: Row[] }
export interface DemoState { catalog: Catalog; slots: (Slot & {postId: string})[]; blocks: (Block & {postId: string})[] }
export const today = () => new Intl.DateTimeFormat('en-CA', {timeZone:'Europe/Moscow', year:'numeric', month:'2-digit', day:'2-digit'}).format(new Date());
export function shiftDay(date: string, delta: number) { const d = new Date(date + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate()+delta); return d.toISOString().slice(0,10); }
export const timestamp = (date: string, time: string) => `${date}T${time.length === 5 ? time+':00' : time}+03:00`;
export const clock = (date: string) => new Intl.DateTimeFormat('ru', {hour:'2-digit', minute:'2-digit', timeZone:'Europe/Moscow'}).format(new Date(date));
export const minutes = (date: string) => { const [h,m] = clock(date).split(':').map(Number); return h*60+m; };
export const duration = (min: number) => `${Math.floor(min/60) ? `${Math.floor(min/60)} ч` : ''}${min%60 ? ` ${Math.round(min%60)} мин` : ''}`.trim() || '0 мин';
export const overlap = (a: Interval,b: Interval) => Date.parse(a.startsAt)<Date.parse(b.endsAt) && Date.parse(b.startsAt)<Date.parse(a.endsAt);
export function subtract(windows: Interval[], busy: Interval[]): Interval[] {
  return windows.flatMap(w => {
    let cursor=Date.parse(w.startsAt); const end=Date.parse(w.endsAt); const free: Interval[]=[];
    for (const b of [...busy].filter(b=>overlap(w,b)).sort((a,b)=>Date.parse(a.startsAt)-Date.parse(b.startsAt))) {
      if (Date.parse(b.startsAt)>cursor) free.push({startsAt:new Date(cursor).toISOString(),endsAt:b.startsAt});
      cursor=Math.max(cursor,Date.parse(b.endsAt));
    }
    if(cursor<end) free.push({startsAt:new Date(cursor).toISOString(),endsAt:w.endsAt}); return free;
  });
}
export function makeDemo(): DemoState {
  const types = ['Замена масла','Диагностика','Плановое ТО','Подвеска и тормоза','Шиномонтаж','Электрика'];
  const workTypes=types.map((name,i)=>({id:`w${i}`,name,defaultDurationMinutes:[60,90,90,120,60,90][i],isActive:true}));
  const names=['Универсальный','Диагностика','Слесарные работы','Шиномонтаж','Электрика'];
  const posts=names.map((description,i)=>({id:`p${i}`,name:`Пост ${String(i+1).padStart(2,'0')}`,description,isActive:true}));
  const models=[['Škoda','Octavia','А 217 МР 77'],['Volkswagen','Tiguan','К 804 ЕТ 77'],['BMW','320i','М 321 АА 97'],['Kia','K5','Е 165 КС 77'],['Toyota','Camry','В 908 ТМ 97'],['Audi','A6','Т 501 ОР 77'],['Mercedes-Benz','C 200','О 650 ВР 77'],['Renault','Arkana','Р 437 НС 77'],['Mazda','CX-5','А 730 КЕ 97'],['Hyundai','Tucson','С 302 ММ 77'],['Škoda','Rapid','Н 244 ЕК 77'],['Volkswagen','Polo','К 612 АР 77']];
  const vehicles=models.map(([brand,model,plateNumber],i)=>({id:`v${i}`,brand,model,plateNumber,year:2021+i%4,isActive:true}));
  const compatible=[[0,1,2,3],[1,2,5],[0,2,3],[4],[1,5]];
  const catalog: Catalog={timeZone:'Europe/Moscow',vehicles,posts,workTypes,capabilities:posts.flatMap((p,i)=>compatible[i].map(w=>({postId:p.id,workTypeId:`w${w}`}))),workingHours:posts.flatMap(p=>Array.from({length:7},(_,i)=>({postId:p.id,dayOfWeek:i+1,startTime:'08:00:00',endTime:'20:00:00'})))};
  const slots: DemoState['slots']=[]; const blocks: DemoState['blocks']=[];
  const layout=[[0,0,1,8.5,90],[0,1,2,10.5,90],[0,2,3,14,120],[1,3,1,8,120],[1,4,1,11,90],[1,5,5,15,90],[2,6,3,9,120],[2,7,3,13,90],[2,8,2,16,90],[3,9,4,8.5,60],[3,10,4,13,60],[4,11,5,9,90],[4,5,5,17,90]];
  for(let day=-3;day<=10;day++) {
    const date=shiftDay(today(),day);
    layout.forEach(([p,v,w,h,len],i)=>{
      if(day!==0 && (i+day+7)%4===0)return;
      const startsAt=timestamp(date,`${String(Math.floor(h)).padStart(2,'0')}:${h%1?'30':'00'}`);
      const id=`demo-${day}-${i}`;
      slots.push({id,sessionId:`s-${id}`,postId:`p${p}`,vehicleId:`v${v}`,vehicle:vehicles[v],startsAt,endsAt:new Date(Date.parse(startsAt)+len*60000).toISOString(),status:'planned',version:1,works:[{id:`work-${id}`,workTypeId:`w${w}`,nameSnapshot:types[w],plannedDurationMinutes:len}]});
    });
    blocks.push({id:`block-${day}`,postId:'p3',startsAt:timestamp(date,'10:00'),endsAt:timestamp(date,'12:00'),reason:'Калибровка оборудования'});
  }
  return {catalog,slots,blocks};
}
const storageKey='post-workshop-demo-v1';
export function readDemo(): DemoState { try {const raw=localStorage.getItem(storageKey); if(raw) {const state=JSON.parse(raw);if(state?.catalog?.posts && Array.isArray(state.slots))return state;}}catch{} return makeDemo(); }
export function saveDemo(state: DemoState) { try {localStorage.setItem(storageKey,JSON.stringify(state)); return true;}catch{return false;} }
export function demoSchedule(state: DemoState,date: string): Schedule {
  const range={startsAt:timestamp(date,'00:00'),endsAt:timestamp(shiftDay(date,1),'00:00')};
  const day=new Date(date+'T12:00:00Z').getUTCDay()||7;
  return {timeZone:'Europe/Moscow', posts:state.catalog.posts.map(p=>{
    const slots=state.slots.filter(s=>s.postId===p.id && s.status!=='cancelled' && overlap(s,range));
    const blocks=state.blocks.filter(b=>b.postId===p.id && overlap(b,range));
    const workingIntervals=state.catalog.workingHours.filter(h=>h.postId===p.id && h.dayOfWeek===day).map(h=>({startsAt:timestamp(date,h.startTime),endsAt:timestamp(date,h.endTime)}));
    return {...p,slots,blocks,workingIntervals,freeIntervals:p.isActive?subtract(workingIntervals,[...slots,...blocks]):[]};
  })};
}
let csrf='';
export async function getCsrf() { const result=await fetch('/api/auth/csrf',{credentials:'include'}); if(!result.ok)throw new Error('Не удалось подключиться к серверу.'); csrf=(await result.json()).token; }
export async function api<T=unknown>(path: string,method='GET',body?: unknown): Promise<T> {
  if(method!=='GET'&&!csrf)await getCsrf();
  const response=await fetch(`/api${path}`,{method,credentials:'include',headers:{'Content-Type':'application/json',...(method!=='GET'?{'X-CSRF-TOKEN':csrf}:{})},...(body!==undefined?{body:JSON.stringify(body)}:{})});
  if(response.status===429)throw new Error('Слишком много попыток. Подождите минуту.');
  if(!response.ok){let message='Не удалось выполнить запрос. Попробуйте ещё раз.';try{const error=await response.json();message=error.title||message;}catch{} if(response.status===401&&path!=='/auth/login'){message='Сессия завершена. Войдите снова.';csrf='';window.dispatchEvent(new Event('session-expired'));}throw new Error(message);}
  if(response.status===204 || (path==='/auth/register'&&response.status===201))return undefined as T; return response.json();
}
export async function login(email:string,password:string) { await getCsrf();const user=await api<{id:string;fullName:string;role:string}>('/auth/login','POST',{email,password});await getCsrf();return user; }
