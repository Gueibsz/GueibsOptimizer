//! PoC 14.5: janela mínima com o medidor da pontuação em Slint.
//! O valor é de DEMONSTRAÇÃO (padrão 72, ou o número passado na linha de comando); nada é lido do sistema.
#![windows_subsystem = "windows"]

slint::slint! {
    import { Button } from "std-widgets.slint";

    export component GaugeWindow inherits Window {
        title: "Gueibs Optimizer · PoC Slint";
        min-width: 420px;
        min-height: 400px;
        in property <float> score: 72;
        callback quit();

        VerticalLayout {
            alignment: center;
            spacing: 8px;
            Text { text: "Gueibs Optimizer · PoC Slint"; font-size: 20px; horizontal-alignment: center; }
            Rectangle {
                width: 260px;
                height: 260px;
                // Mesmo desenho do medidor do app: arco de 270°, começa embaixo à esquerda.
                Path {
                    width: 260px; height: 260px;
                    viewbox-x: -130; viewbox-y: -130; viewbox-width: 260; viewbox-height: 260;
                    stroke: #3c3c3c; stroke-width: 14px; fill: transparent;
                    MoveTo { x: 110 * cos(135deg); y: 110 * sin(135deg); }
                    ArcTo { x: 110 * cos(45deg); y: 110 * sin(45deg); radius-x: 110; radius-y: 110; large-arc: true; sweep: true; }
                }
                Path {
                    property <angle> end: 135deg + 270deg * clamp(root.score, 0, 100) / 100;
                    width: 260px; height: 260px;
                    viewbox-x: -130; viewbox-y: -130; viewbox-width: 260; viewbox-height: 260;
                    stroke: #dc3228; stroke-width: 14px; fill: transparent;
                    MoveTo { x: 110 * cos(135deg); y: 110 * sin(135deg); }
                    ArcTo { x: 110 * cos(end); y: 110 * sin(end); radius-x: 110; radius-y: 110; large-arc: clamp(root.score, 0, 100) > 66.67; sweep: true; }
                }
                Text { text: round(root.score); font-size: 56px; }
                Text { y: 165px; text: "pontuação (demonstração)"; font-size: 14px; color: #888888; }
            }
            HorizontalLayout {
                alignment: center;
                Button { text: "Sair"; clicked => { root.quit(); } }
            }
        }
    }
}

fn main() -> Result<(), slint::PlatformError> {
    let score = std::env::args().nth(1).and_then(|a| a.parse::<f32>().ok()).filter(|v| v.is_finite()).unwrap_or(72.0);
    let w = GaugeWindow::new()?;
    w.set_score(score);
    w.on_quit(|| {
        let _ = slint::quit_event_loop();
    });
    w.run()
}
