// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "MacText",
    platforms: [
        .macOS(.v15)
    ],
    targets: [
        .executableTarget(
            name: "MacText",
            path: "MacText",
            exclude: [
                "Resources",
                "Info.plist",
                "MacText.entitlements"
            ],
            swiftSettings: [
                .swiftLanguageMode(.v5)
            ],
            linkerSettings: [
                .unsafeFlags(["-Xlinker", "-sectcreate", "-Xlinker", "__TEXT", "-Xlinker", "__info_plist", "-Xlinker", "MacText/Info.plist"])
            ]
        ),
        .testTarget(
            name: "MacTextTests",
            dependencies: ["MacText"],
            path: "MacTextTests",
            swiftSettings: [
                .swiftLanguageMode(.v5)
            ]
        ),
    ]
)
