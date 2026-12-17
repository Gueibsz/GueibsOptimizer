//! PoC 14.5: janela mínima com o medidor da pontuação em egui (eframe).
//! O valor é de DEMONSTRAÇÃO (padrão 72, ou o número passado na linha de comando); nada é lido do sistema.
#![windows_subsystem = "windows"]

use eframe::egui::{self, Align2, Color32, FontId, Pos2, Sense, Stroke, Vec2};

struct Gauge {
    score: f32,
}

fn arc(center: Pos2, r: f32, from: f32, to: f32) -> Vec<Pos2> {
    let n = 64;
    (0..=n).map(|i| {
        let a = from + (to - from) * i as f32 / n as f32;
        Pos2::new(center.x + r * a.cos(), center.y + r * a.sin())
    }).collect()
}

impl eframe::App for Gauge {
    fn ui(&mut self, ui: &mut egui::Ui, _frame: &mut eframe::Frame) {
        egui::CentralPanel::default().show(ui, |ui| {
            ui.vertical_centered(|ui| {
                ui.heading("Gueibs Optimizer · PoC egui");
                let (rect, _) = ui.allocate_exact_size(Vec2::new(260.0, 260.0), Sense::hover());
                let p = ui.painter();
                let c = rect.center();
                // Mesmo desenho do medidor do app: arco de 270°, começa embaixo à esquerda.
                let start = 135f32.to_radians();
                let sweep = 270f32.to_radians();
                p.line(arc(c, 110.0, start, start + sweep), Stroke::new(14.0, Color32::from_gray(60)));
                let fill = self.score.clamp(0.0, 100.0) / 100.0;
                p.line(arc(c, 110.0, start, start + sweep * fill), Stroke::new(14.0, Color32::from_rgb(220, 50, 40)));
                p.text(c, Align2::CENTER_CENTER, format!("{:.0}", self.score), FontId::proportional(56.0), ui.visuals().text_color());
                p.text(c + Vec2::new(0.0, 46.0), Align2::CENTER_CENTER, "pontuação (demonstração)", FontId::proportional(14.0), ui.visuals().weak_text_color());
                if ui.button("Sair").clicked() {
                    ui.ctx().send_viewport_cmd(egui::ViewportCommand::Close);
                }
            });
        });
    }
}

fn main() -> eframe::Result {
    let score = std::env::args().nth(1).and_then(|a| a.parse::<f32>().ok()).filter(|v| v.is_finite()).unwrap_or(72.0);
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default().with_title("Gueibs Optimizer · PoC egui").with_inner_size([420.0, 400.0]),
        ..Default::default()
    };
    eframe::run_native("gauge_egui", options, Box::new(move |_| Ok(Box::new(Gauge { score }))))
}
