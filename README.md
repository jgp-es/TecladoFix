# TecladoFix

Utilidad ligera y offline para Windows diseñada para seguir escribiendo con normalidad cuando dejan de funcionar varias teclas (por defecto `4, 5, r, t, f, g, v, b`).

## Qué hace

1. **Triple pulsación configurable**  
   Pulsa 3 veces una tecla vecina para escribir la tecla rota:
   - `333` → `4`
   - `666` → `5`
   - `eee` → `r` / `EEE` → `R`
   - `yyy` → `t` / `YYY` → `T`
   - `ddd` → `f` / `DDD` → `F`
   - `hhh` → `g` / `HHH` → `G`
   - `ccc` → `v` / `CCC` → `V`
   - `nnn` → `b` / `NNN` → `B`

   Si pulsas **`Retroceso`** justo después de un reemplazo, vuelve al texto original (ej. `4` → `333`).

2. **Autocompletado inteligente en español**  
   Usa el diccionario de frecuencias [`es_50k.txt`](es_50k.txt) (de [hermitdave/FrequencyWords](https://github.com/hermitdave/FrequencyWords)) para reconstruir palabras a las que les falten las teclas configuradas:
   - Reconoce palabras con y sin tilde (ej. `cabia` / `cabía`).
   - Respeta contracciones y abreviaturas frecuentes (`ns`, `pq`, `xq`, `tb`, etc.).
   - Prioriza palabras comunes frente a palabras muy raras que coincidan al perder una letra (ej. `oda` → `toda`, `ale` → `vale`, `po` → `por`).
   - Aprende localmente tus preferencias de escritura en `user_freq.txt` (excluido de Git por privacidad).

3. **Atajos rápidos**
   - **`Retroceso`** inmediatamente después de una corrección: deshace el cambio y penaliza la sugerencia incorrecta.
   - **`F8`** inmediatamente después de una corrección: alterna entre las demás palabras candidatas.

4. **Interfaz gráfica offline y bandeja del sistema (`TF`)**  
   Permite activar/pausar TecladoFix, el autocompletado y la triple pulsación; elegir qué teclas no funcionales faltan; añadir o quitar atajos de triple pulsación; y editar tu lista personal de palabras ignoradas (`palabras_ignorar.txt`).

## Uso

Ejecuta directamente **`TecladoFix.exe`** manteniendo **`es_50k.txt`** en la misma carpeta.

- Al cerrar la ventana (`X`), la aplicación se minimiza a la bandeja del sistema (icono azul **`TF`**).
- Haz doble clic en el icono **`TF`** para volver a abrir la configuración, o clic derecho para pausar/salir.

## Compilación

No requiere instalar Python, AutoHotkey ni dependencias externas. Ejecuta **`compilar.bat`**, que utiliza el compilador C# integrado de Windows (`.NET Framework 4`, `csc.exe`) para generar `TecladoFix.exe` a partir de `Program.cs`.

## Archivos incluidos

- `Program.cs` — Código fuente completo (hook de teclado, motor de autocorrección y GUI WinForms).
- `TecladoFix.exe` — Ejecutable compilado listo para usar.
- `es_50k.txt` — Diccionario español ordenado por frecuencia.
- `config.txt` — Configuración por defecto.
- `compilar.bat` — Script de compilación en un clic.
