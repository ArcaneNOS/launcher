fn main() {
    let config = slint_build::CompilerConfiguration::new().with_style(String::from("fluent"));
    slint_build::compile_with_config("ui/app.slint", config).expect("failed to compile Slint UI");

    if cfg!(target_os = "windows") {
        embed_resource::compile("launcher-desktop.rc", embed_resource::NONE)
            .manifest_required()
            .expect("failed to compile Windows resources");
    }
}
