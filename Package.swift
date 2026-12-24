// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "evel-web",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(name: "evel-web", swiftSettings: [.defaultIsolation(MainActor.self)]),
        .testTarget(name: "evel-webTests", dependencies: ["evel-web"]),
    ],
    swiftLanguageModes: [.v5]
)
