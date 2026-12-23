import { useEffect, useRef, useState, type FormEvent } from 'react';
import { ArrowRightIcon, EyeIcon, EyeSlashIcon, ArrowsClockwiseIcon } from '@phosphor-icons/react';
import { api, login } from './data';

type Mode = 'login' | 'register' | 'recover';
export function LoginForm({onLogin}: {onLogin: (user: {fullName:string;role:string}) => void}) {
  const [mode,setMode] = useState<Mode>('login');
  const [email,setEmail] = useState('');
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  const [busy,setBusy] = useState(false);
  const sending = useRef(false);
  const [visible,setVisible] = useState(false);
  const [mismatch,setMismatch] = useState(false);
  const [challenge,setChallenge] = useState(0);
  const [captcha,setCaptcha] = useState<{id:string; image:string} | null>(null);
  const [captchaError,setCaptchaError] = useState('');
  function refreshCaptcha() {
    setCaptcha(null);
    setCaptchaError('');
    setChallenge(value=>value+1);
  }
  useEffect(()=>{
    if (mode!=='register') return;
    let active = true;
    api<{id:string; image:string}>('/auth/challenge')
      .then(result=>{ if (active) setCaptcha(result); })
      .catch(e=>{ if (active) setCaptchaError(e.message); });
    return ()=>{ active=false; };
  },[mode,challenge]);
  function select(next:Mode) {
    refreshCaptcha();
    setVisible(false);
    setMismatch(false);
    setError(''); setNotice(''); setMode(next);
  }
  async function submit(event:FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (sending.current) return;
    const data = new FormData(event.currentTarget);
    const password = String(data.get('password'));
    setError(''); setNotice('');
    sending.current = true; setBusy(true);
    try {
      if (mode==='register') {
        const confirmPassword = String(data.get('confirmPassword'));
        if (password!==confirmPassword) { setMismatch(true); return; }
        if (!captcha) return;
        try {
          await api('/auth/register','POST',{fullName:data.get('fullName'),email,password,confirmPassword,captchaId:captcha.id,captchaCode:data.get('captchaCode')});
        } catch (e) {
          refreshCaptcha();
          throw e;
        }
        select('login');
        setNotice('Аккаунт создан. Войдите с указанным паролем.');
      } else onLogin(await login(email,password));
    } catch (e) {setError((e as Error).message);}
    finally {sending.current=false;setBusy(false);}
  }
  if (mode==='recover') return <section><h3>Восстановление пароля</h3><p className="auth-status">Восстановление по почте пока недоступно. Обратитесь к администратору.</p><button className="text-button" onClick={()=>select('login')}>Войти</button></section>;
  const registering = mode==='register';
  return <form key={mode} className={registering?'drawer-form registration':'drawer-form'} onSubmit={submit} onInput={event=>{
    if (!registering) return;
    const fields = new FormData(event.currentTarget);
    setMismatch(Boolean(fields.get('confirmPassword')) && fields.get('password')!==fields.get('confirmPassword'));
  }}>
    <div className="form-scroll">
      {registering ? <div className="registration-heading">
        <h3>Регистрация</h3>
        <span>Уже есть аккаунт? <button type="button" disabled={busy} onClick={()=>select('login')}>Войти</button></span>
      </div> : <h3>Вход</h3>}
      {notice&&<p className="auth-status" role="status">{notice}</p>}
      {registering&&<label className="field-label">Ваше имя<input name="fullName" required maxLength={200} autoComplete="name" /></label>}
      <label className="field-label">Электронная почта<input type="email" name="email" required maxLength={254} autoComplete={registering?'email':'username'} value={email} onInput={e=>setEmail(e.currentTarget.value)} /></label>
      <div className="password-field">
        <label className="field-label"><span>Пароль {registering&&<small>от 12 символов</small>}</span><input name="password" type={visible?'text':'password'} required minLength={registering?12:1} maxLength={256} autoComplete={registering?'new-password':'current-password'} /></label>
        <button type="button" aria-label={visible?'Скрыть пароль':'Показать пароль'} aria-pressed={visible} onClick={()=>setVisible(!visible)}>
          {visible?<EyeSlashIcon size={20}/>:<EyeIcon size={20}/>}
        </button>
      </div>
      {registering&&<>
        <label className="field-label">Повторите пароль<input name="confirmPassword" type={visible?'text':'password'} required maxLength={256} autoComplete="new-password" aria-invalid={mismatch} aria-describedby={mismatch?'password-error':undefined} /></label>
        {mismatch&&<div id="password-error" className="form-error" role="status">Пароли не совпадают.</div>}
        <div className="field-label captcha-field">
          <label htmlFor="captcha-code">Введите 5 цифр с картинки</label>
          <div className="captcha-row">
            {captcha ? <img src={captcha.image} alt="Проверочный код" /> :
              <span role="status">{captchaError?'Нет картинки':'Загрузка…'}</span>}
            <button type="button" aria-label="Обновить картинку" title="Обновить картинку"
              disabled={busy||(!captcha&&!captchaError)} onClick={()=>{setError('');refreshCaptcha();}}>
              <ArrowsClockwiseIcon size={20}/>
            </button>
            <input id="captcha-code" key={challenge} name="captchaCode" inputMode="numeric"
              autoComplete="off" required pattern="[0-9]{5}" maxLength={5} disabled={busy||!captcha} />
          </div>
          {captchaError&&<span className="form-error" role="alert">{captchaError}</span>}
        </div>
      </>}
      {error&&<div className="form-error" role="alert">{error}</div>}
    </div>
    <div className="drawer-actions single">
      <button className="button primary" disabled={busy||(registering&&!captcha)}>
        {busy?'Подождите…':registering?'Создать аккаунт':'Войти в систему'}
        {!busy&&<ArrowRightIcon size={18}/>}
      </button>
    </div>
    {!registering&&<div className="auth-links">
      <button type="button" disabled={busy} onClick={()=>select('register')}>Регистрация</button>
      <button type="button" disabled={busy} onClick={()=>select('recover')}>Забыли пароль?</button>
    </div>}
  </form>;
}
